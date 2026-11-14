using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Seasons;
using Kitchen.Domain.Enums;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Seasons;

/// <summary>
/// KV2 (BRD SE-4): the close blockers of a kitchen's season, each with its one-click way out: open production lines, open
/// material requests, draft write-offs and returns, distributions not delivered, pending extras, open purchase orders and
/// pending return receipts in the store, the kitchen store's balance (return it, or carry it over - R2), and meal batches with
/// servings left. Open operational plans are NOT blockers - season close ends them (OP-7, K5).
/// </summary>
internal static class SeasonCloseCheckBuilder
{
    public static async Task<IReadOnlyList<SeasonCloseBlocker>> BuildAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, Guid kitchenId, Guid seasonId, bool carryOver, CancellationToken ct)
    {
        List<SeasonCloseBlocker> blockers = [];

        var lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext)
            .Where(l => l.SeasonId == seasonId && l.Status != ProductionLineStatus.Produced && l.Status != ProductionLineStatus.ClosedShort
                && l.Status != ProductionLineStatus.Cancelled)
            .OrderBy(l => l.Number).Select(l => new { l.Id, l.Number, l.Status, l.RunCount }).ToListAsync(ct);
        blockers.AddRange(lines.Select(l => Doc("OpenProductionLine", l.RunCount > 0 ? "CloseShort" : "Cancel", l.Id, l.Number, l.Status.ToString())));

        var pendingExtras = await db.ProductionExtras.ApplyKitchenScope(kitchenContext)
            .Where(e => e.KitchenId == kitchenId && e.Status == ExtraStatus.PendingApproval)
            .OrderBy(e => e.Number).Select(e => new { e.Id, e.Number, e.Status }).ToListAsync(ct);
        blockers.AddRange(pendingExtras.Select(e => Doc("PendingExtra", "ApproveOrReject", e.Id, e.Number, e.Status.ToString())));

        var requests = await db.MaterialRequests.ApplyKitchenScope(kitchenContext)
            .Where(r => r.SeasonId == seasonId
                && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled))
            .OrderBy(r => r.Number).Select(r => new { r.Id, r.Number, r.Status }).ToListAsync(ct);
        blockers.AddRange(requests.Select(r => Doc(
            "OpenMaterialRequest", r.Status == MaterialRequestStatus.PartiallyFulfilled ? "Close" : "Cancel", r.Id, r.Number, r.Status.ToString())));

        var writeOffs = await db.MaterialWriteOffs.ApplyKitchenScope(kitchenContext)
            .Where(w => w.SeasonId == seasonId && w.Status == DocumentStatus.Draft)
            .OrderBy(w => w.Number).Select(w => new { w.Id, w.Number }).ToListAsync(ct);
        blockers.AddRange(writeOffs.Select(w => Doc("DraftWriteOff", "ConfirmOrCancel", w.Id, w.Number, nameof(DocumentStatus.Draft))));

        var returns = await db.KitchenReturns.ApplyKitchenScope(kitchenContext)
            .Where(r => r.SeasonId == seasonId && r.Status == DocumentStatus.Draft)
            .OrderBy(r => r.Number).Select(r => new { r.Id, r.Number }).ToListAsync(ct);
        blockers.AddRange(returns.Select(r => Doc("DraftKitchenReturn", "ConfirmOrDelete", r.Id, r.Number, nameof(DocumentStatus.Draft))));

        var distributions = await db.MealDistributions.ApplyKitchenScope(kitchenContext)
            .Where(d => d.SeasonId == seasonId && d.Status != MealDistributionStatus.Delivered && d.Status != MealDistributionStatus.Cancelled)
            .OrderBy(d => d.Number).Select(d => new { d.Id, d.Number, d.Status }).ToListAsync(ct);
        blockers.AddRange(distributions.Select(d => Doc("OpenMealDistribution", "DeliverOrCancel", d.Id, d.Number, d.Status.ToString())));

        KitchenStoreCloseState storeState = await stores.GetCloseStateAsync(kitchenId, ct);
        blockers.AddRange(storeState.OpenPurchaseOrders.Select(p =>
            Doc("OpenPurchaseOrder", p.Status == "PartiallyReceived" ? "CloseShort" : "Cancel", p.Id, p.Number, p.Status)));
        blockers.AddRange(storeState.PendingReturns.Select(r => Doc("OpenStoreDocument", "ReceiveOrCancel", r.Id, r.Number, "Pending")));
        if (!carryOver)
        {
            blockers.AddRange(storeState.Stock.Select(s => new SeasonCloseBlocker(
                "KitchenStoreStock", "ReturnOrCarryOver", null, s.WarehouseCode, null, s.ProductId, s.ProductNameAr, s.WarehouseId, s.Quantity)));
        }

        var batches = await db.MealBatches.ApplyKitchenScope(kitchenContext)
            .Where(b => b.SeasonId == seasonId && b.RemainingQty > 0)
            .Join(db.Meals, b => b.MealId, m => m.Id, (b, m) => new { b.Id, b.Number, m.NameAr, b.RemainingQty, b.UseByUtc })
            .OrderBy(b => b.UseByUtc).ThenBy(b => b.Id)
            .ToListAsync(ct);
        blockers.AddRange(batches.Select(b => new SeasonCloseBlocker(
            "MealBatchRemaining", "DistributeOrWaste", b.Id, b.Number, null, null, b.NameAr, null, b.RemainingQty)));

        return blockers;
    }

    private static SeasonCloseBlocker Doc(string kind, string action, Guid id, string number, string status) =>
        new(kind, action, id, number, status, null, null, null, null);
}
