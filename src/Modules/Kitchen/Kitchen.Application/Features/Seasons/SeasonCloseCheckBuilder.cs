using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Seasons;
using Kitchen.Domain.Enums;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Seasons;

/// <summary>
/// SE-A1 (N7): every blocker that keeps a kitchen's season open, each with its one-click way out. Kitchen-
/// wide (every open document of the kitchen, whatever season stamped it - at most one season is ever
/// Active, and a previous season could only close with nothing open). Kitchen reads go through
/// <c>ApplyKitchenScope</c>; the Inventory side (store stock, open POs) through
/// <see cref="IKitchenStoreStockReader.GetCloseStateAsync"/>. Used by the close-check query and by close
/// itself, so the two can never disagree.
/// </summary>
internal static class SeasonCloseCheckBuilder
{
    public static async Task<IReadOnlyList<SeasonCloseBlocker>> BuildAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, IProductDirectory products,
        Guid kitchenId, CancellationToken ct)
    {
        List<SeasonCloseBlocker> blockers = [];

        var orders = await db.ProductionOrders.ApplyKitchenScope(kitchenContext)
            .Where(o => o.KitchenId == kitchenId && o.Status != ProductionOrderStatus.Produced && o.Status != ProductionOrderStatus.Cancelled)
            .OrderBy(o => o.Number).Select(o => new { o.Id, o.Number, o.Status }).ToListAsync(ct);
        blockers.AddRange(orders.Select(o => Doc("OpenProductionOrder", "Cancel", o.Id, o.Number, o.Status.ToString())));

        // KX (plan §3.5): an extra pending approval blocks the close - the approver decides first. (An extra's open purchase
        // order is already listed below under OpenPurchaseOrder: it carries the kitchen as SourceKitchenId, C8.)
        var pendingExtras = await db.ProductionExtras.ApplyKitchenScope(kitchenContext)
            .Where(e => e.KitchenId == kitchenId && e.Status == ExtraStatus.PendingApproval)
            .OrderBy(e => e.Number).Select(e => new { e.Id, e.Number, e.Status }).ToListAsync(ct);
        blockers.AddRange(pendingExtras.Select(e => Doc("PendingExtra", "ApproveOrReject", e.Id, e.Number, e.Status.ToString())));

        // FIX-4 (m3): since FIX-1 (D1) an Approved plan can outlive its orders; once the season (and the kitchen) closes its
        // own Close returns Kitchen.Inactive - so it must be closed first.
        var plans = await db.ProductionPlans.ApplyKitchenScope(kitchenContext)
            .Where(p => p.KitchenId == kitchenId && p.Status == ProductionPlanStatus.Approved)
            .OrderBy(p => p.Number).Select(p => new { p.Id, p.Number, p.Status }).ToListAsync(ct);
        blockers.AddRange(plans.Select(p => Doc("ApprovedPlan", "Close", p.Id, p.Number, p.Status.ToString())));

        var requests = await db.MaterialRequests.ApplyKitchenScope(kitchenContext)
            .Where(r => r.KitchenId == kitchenId
                && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyIssued))
            .OrderBy(r => r.Number).Select(r => new { r.Id, r.Number, r.Status }).ToListAsync(ct);
        blockers.AddRange(requests.Select(r => Doc(
            "OpenMaterialRequest", r.Status == MaterialRequestStatus.PartiallyIssued ? "Close" : "Cancel", r.Id, r.Number, r.Status.ToString())));

        var deliveries = await db.KitchenDeliveries.ApplyKitchenScope(kitchenContext)
            .Where(d => d.KitchenId == kitchenId && d.Status == KitchenDeliveryStatus.Pending)
            .OrderBy(d => d.Number).Select(d => new { d.Id, d.Number }).ToListAsync(ct);
        blockers.AddRange(deliveries.Select(d => Doc("PendingDelivery", "Receive", d.Id, d.Number, nameof(KitchenDeliveryStatus.Pending))));

        var writeOffs = await db.MaterialWriteOffs.ApplyKitchenScope(kitchenContext)
            .Where(w => w.KitchenId == kitchenId && w.Status == DocumentStatus.Draft)
            .OrderBy(w => w.Number).Select(w => new { w.Id, w.Number }).ToListAsync(ct);
        blockers.AddRange(writeOffs.Select(w => Doc("DraftWriteOff", "ConfirmOrCancel", w.Id, w.Number, nameof(DocumentStatus.Draft))));

        var returns = await db.KitchenMaterialReturns.ApplyKitchenScope(kitchenContext)
            .Where(r => r.KitchenId == kitchenId && r.Status == DocumentStatus.Draft)
            .OrderBy(r => r.Number).Select(r => new { r.Id, r.Number }).ToListAsync(ct);
        blockers.AddRange(returns.Select(r => Doc("DraftMaterialReturn", "ConfirmOrCancel", r.Id, r.Number, nameof(DocumentStatus.Draft))));

        var distributions = await db.MealDistributions.ApplyKitchenScope(kitchenContext)
            .Where(d => d.KitchenId == kitchenId && d.Status == DocumentStatus.Draft)
            .OrderBy(d => d.Number).Select(d => new { d.Id, d.Number }).ToListAsync(ct);
        blockers.AddRange(distributions.Select(d => Doc("DraftMealDistribution", "ConfirmOrCancel", d.Id, d.Number, nameof(DocumentStatus.Draft))));

        KitchenStoreCloseState storeState = await stores.GetCloseStateAsync(kitchenId, ct);
        // FIX-1 (A1): a partly received PO can't be cancelled (it has receipts) - its way out is "close short".
        blockers.AddRange(storeState.OpenPurchaseOrders.Select(p =>
            Doc("OpenPurchaseOrder", p.Status == "PartiallyReceived" ? "CloseShort" : "Cancel", p.Id, p.Number, p.Status)));
        blockers.AddRange(storeState.PendingReturns.Select(r => Doc("PendingReturnReceipt", "Receive", r.Id, r.Number, "Pending")));

        var kitchenStock = await db.KitchenStock.ApplyKitchenScope(kitchenContext)
            .Where(s => s.KitchenId == kitchenId && s.Quantity > 0)
            .GroupBy(s => new { s.ProductId, s.WarehouseId })
            .Select(g => new { g.Key.ProductId, g.Key.WarehouseId, Quantity = g.Sum(s => s.Quantity) })
            .ToListAsync(ct);
        Dictionary<Guid, string> productNames = kitchenStock.Count == 0
            ? []
            : (await products.GetAsync([.. kitchenStock.Select(s => s.ProductId).Distinct()], ct)).ToDictionary(p => p.Id, p => p.NameAr);
        blockers.AddRange(kitchenStock
            .OrderBy(s => productNames.GetValueOrDefault(s.ProductId), StringComparer.Ordinal)
            .Select(s => new SeasonCloseBlocker(
                "KitchenStock", "ReturnToWarehouse", null, null, null, s.ProductId, productNames.GetValueOrDefault(s.ProductId), s.WarehouseId, s.Quantity)));

        blockers.AddRange(storeState.Stock.Select(s => new SeasonCloseBlocker(
            "KitchenStoreStock", "TransferToMainWarehouse", null, s.WarehouseCode, null, s.ProductId, s.ProductNameAr, s.WarehouseId, s.Quantity)));

        var batches = await db.MealBatches.ApplyKitchenScope(kitchenContext)
            .Where(b => b.KitchenId == kitchenId && b.RemainingQty > 0)
            .Join(db.Meals, b => b.MealId, m => m.Id, (b, m) => new { b.Id, m.Code, m.NameAr, b.RemainingQty, b.UseByUtc })
            .OrderBy(b => b.UseByUtc).ThenBy(b => b.Id)
            .ToListAsync(ct);
        blockers.AddRange(batches.Select(b => new SeasonCloseBlocker(
            "MealBatchRemaining", "DistributeOrWaste", b.Id, b.Code, null, null, b.NameAr, null, b.RemainingQty)));

        return blockers;
    }

    private static SeasonCloseBlocker Doc(string kind, string action, Guid id, string number, string status) =>
        new(kind, action, id, number, status, null, null, null, null);
}
