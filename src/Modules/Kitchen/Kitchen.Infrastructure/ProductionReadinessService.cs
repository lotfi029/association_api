using Inventory.Contracts;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure;

/// <summary>
/// KW-A (K5), reworked by SE-A2 (F2). Moves released production orders between AwaitingMaterials, Ready and
/// MaterialsRejected as their materials arrive, are rejected, or a request is closed short. One place, called
/// from every handler that can change readiness: <c>ReceiveKitchenDelivery</c>, <c>CloseMaterialRequest</c>,
/// <c>RejectMaterialRequest</c>, <c>MaterialsIssuedToKitchenHandler</c>, the release, re-request, the top-up
/// (<c>PurchaseOrderReceivedHandler</c>) and its manual fallback.
/// <para>
/// <b>Location.</b> Infrastructure, beside <c>KitchenStockEngine</c>: the inbox handlers live here, and
/// <c>Kitchen.Application.csproj</c> references <c>Kitchen.Infrastructure.csproj</c> - never the reverse.
/// </para>
/// <para>
/// <b>Flush first.</b> Both entry points call <c>SaveChangesAsync</c> before reading, so the caller's pending
/// changes are visible. Every caller runs inside <c>DomainEventDispatchDecorator</c> or
/// <c>InboxDedupeDecorator</c>'s own transaction, so the flush commits nothing on its own (R4, KW-A).
/// </para>
/// <para>
/// <b>Readiness (SE-A2 F2).</b> An AwaitingMaterials order is a candidate when <b>all</b> its active
/// <see cref="ProductionOrderRequest"/> links point at Issued or Closed requests with no Pending delivery,
/// <b>and</b> its purchase order (if any) is no longer open (Draft/Sent/PartiallyReceived, read through
/// <see cref="IPurchaseOrderDirectory"/>). An active link to a Rejected <b>or Cancelled</b> request (FIX-1 A3) makes the
/// order MaterialsRejected (a re-request supersedes that link). Candidates are grouped <b>per plan</b>, oldest
/// plan first (<c>CreatedAtUtc</c>, then id), manual orders last; a group becomes Ready together when kitchen
/// stock covers it (C4).
/// </para>
/// <para>
/// <b>"Stock covers" (R1).</b> Free stock from <see cref="KitchenFreeStock"/> (FIX-1 A4 - the one rule: not expired as of
/// today, minus the Ready orders outside the group), compared per product with the group's summed <c>ActualQty</c>. A
/// group made Ready earlier in the pass is reserved for later groups (in memory - it is not saved yet). S1: nothing is
/// ever demoted from Ready here.
/// </para>
/// <para>
/// <b>Lock (FIX-1 C7).</b> <see cref="RefreshForKitchenAsync"/> takes <see cref="KitchenReadinessLock"/> first (before the
/// flush), so two concurrent passes for one kitchen serialise and can never both reserve the same stock.
/// </para>
/// <para>
/// <b>AMS0002-exempt, per-method</b>: reads kitchen-scoped sets with no scope gate - every caller has already
/// passed its own kitchen scope check (or is a system-authored inbox handler / Inventory's org-wide reject), the
/// same shape as <c>KitchenStockEngine</c>. Kitchen's non-handler-helper list in CLAUDE.md names this class.
/// </para>
/// </summary>
internal static class ProductionReadinessService
{
    private static readonly string[] OpenPurchaseOrderStatuses = ["Draft", "Sent", "PartiallyReceived"];

    /// <summary>The request's own outcome: Rejected or Cancelled (FIX-1 A3) → the AwaitingMaterials orders actively linked
    /// to it become MaterialsRejected; Issued or Closed → the kitchen pass decides Ready.</summary>
#pragma warning disable AMS0002 // readiness helper - every caller already scope-checked or is system-authored; see class doc comment
    public static async Task RefreshForRequestAsync(
        KitchenDbContext db, IPurchaseOrderDirectory purchaseOrders, Guid requestId, DateOnly today, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);

        MaterialRequest? request = await db.MaterialRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (request is null)
        {
            return;
        }

        if (request.Status is MaterialRequestStatus.Rejected or MaterialRequestStatus.Cancelled)
        {
            IQueryable<Guid> linked = db.ProductionOrderRequests
                .Where(l => l.MaterialRequestId == requestId && l.IsActive)
                .Select(l => l.ProductionOrderId);
            List<ProductionOrder> waiting = await db.ProductionOrders
                .Where(o => linked.Contains(o.Id) && o.Status == ProductionOrderStatus.AwaitingMaterials)
                .ToListAsync(ct);
            foreach (ProductionOrder order in waiting)
            {
                order.MarkMaterialsRejected();
            }

            return;
        }

        if (request.Status is MaterialRequestStatus.Issued or MaterialRequestStatus.Closed)
        {
            await RefreshForKitchenAsync(db, purchaseOrders, request.KitchenId, today, ct);
        }
    }
#pragma warning restore AMS0002

    /// <summary>Every plan group among the kitchen's AwaitingMaterials orders, in C4's order.</summary>
#pragma warning disable AMS0002 // readiness helper - every caller already scope-checked or is system-authored; see class doc comment
    public static async Task RefreshForKitchenAsync(
        KitchenDbContext db, IPurchaseOrderDirectory purchaseOrders, Guid kitchenId, DateOnly today, CancellationToken ct)
    {
        await KitchenReadinessLock.AcquireAsync(db, kitchenId, ct);
        await db.SaveChangesAsync(ct);

        List<ProductionOrder> orders = await db.ProductionOrders
            .Where(o => o.KitchenId == kitchenId
                && (o.Status == ProductionOrderStatus.AwaitingMaterials || o.Status == ProductionOrderStatus.Ready))
            .ToListAsync(ct);
        List<ProductionOrder> waitingAll = [.. orders.Where(o => o.Status == ProductionOrderStatus.AwaitingMaterials)];
        if (waitingAll.Count == 0)
        {
            return;
        }

        Guid[] waitingIds = [.. waitingAll.Select(o => o.Id)];
        var links = await db.ProductionOrderRequests
            .Where(l => waitingIds.Contains(l.ProductionOrderId) && l.IsActive)
            .Select(l => new { l.ProductionOrderId, l.MaterialRequestId })
            .ToListAsync(ct);
        Guid[] requestIds = [.. links.Select(l => l.MaterialRequestId).Distinct()];
        Dictionary<Guid, MaterialRequestStatus> requestStatus = await db.MaterialRequests
            .Where(r => requestIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Status, ct);
        HashSet<Guid> requestsWithPendingDelivery = [.. await db.KitchenDeliveries
            .Where(d => d.RequestId != null && requestIds.Contains(d.RequestId.Value) && d.Status == KitchenDeliveryStatus.Pending)
            .Select(d => d.RequestId!.Value)
            .Distinct()
            .ToListAsync(ct)];
        ILookup<Guid, Guid> linksByOrder = links.ToLookup(l => l.ProductionOrderId, l => l.MaterialRequestId);

        Guid[] purchaseOrderIds = [.. waitingAll.Where(o => o.PurchaseOrderId is not null).Select(o => o.PurchaseOrderId!.Value).Distinct()];
        HashSet<Guid> openPurchaseOrders = purchaseOrderIds.Length == 0
            ? []
            : [.. (await purchaseOrders.GetAsync(purchaseOrderIds, ct)).Where(p => OpenPurchaseOrderStatuses.Contains(p.Status)).Select(p => p.Id)];

        List<ProductionOrder> waiting = [];
        foreach (ProductionOrder order in waitingAll)
        {
            if (linksByOrder[order.Id].Any(r => requestStatus.GetValueOrDefault(r) is MaterialRequestStatus.Rejected or MaterialRequestStatus.Cancelled))
            {
                order.MarkMaterialsRejected();
                continue;
            }

            bool materialsIn = linksByOrder[order.Id].All(r =>
                requestStatus.GetValueOrDefault(r) is MaterialRequestStatus.Issued or MaterialRequestStatus.Closed
                && !requestsWithPendingDelivery.Contains(r));
            bool purchaseOpen = order.PurchaseOrderId is { } po && openPurchaseOrders.Contains(po);
            if (materialsIn && !purchaseOpen)
            {
                waiting.Add(order);
            }
        }

        if (waiting.Count == 0)
        {
            return;
        }

        Guid[] orderIds = [.. orders.Select(o => o.Id)];
        var linesByOrder = (await db.ProductionOrderLines
                .Where(l => orderIds.Contains(l.OrderId))
                .ToListAsync(ct))
            .GroupBy(l => l.OrderId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // C4 group order: per plan, oldest plan first; manual orders (no plan line) last.
        Guid[] planLineIds = [.. waiting.Where(o => o.PlanLineId is not null).Select(o => o.PlanLineId!.Value).Distinct()];
        var planOfLine = await db.ProductionPlanLines
            .Where(l => planLineIds.Contains(l.Id))
            .Join(db.ProductionPlans, l => l.PlanId, p => p.Id, (l, p) => new { LineId = l.Id, PlanId = p.Id, p.CreatedAtUtc, p.PlanDate })
            .ToListAsync(ct);
        var planByLine = planOfLine.ToDictionary(x => x.LineId, x => x.PlanId);
        var planDates = planOfLine.GroupBy(x => x.PlanId).ToDictionary(g => g.Key, g => g.First().PlanDate);
        List<Guid?> groupOrder =
        [
            .. planOfLine.GroupBy(x => x.PlanId).Select(g => g.First()).OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.PlanId).Select(x => (Guid?)x.PlanId),
            null,
        ];

        List<ProductionOrder> madeReady = [];
        foreach (Guid? planId in groupOrder)
        {
            List<ProductionOrder> group = [.. waiting.Where(o =>
                (o.PlanLineId is { } line && planByLine.TryGetValue(line, out Guid p) ? p : (Guid?)null) == planId)];
            if (group.Count == 0)
            {
                continue;
            }

            // FIX-4 (M2): a plan group is checked on max(today, its plan date); the manual group on today.
            DateOnly asOf = KitchenFreeStock.AsOfFor(today, planId is { } pid ? planDates[pid] : (DateOnly?)null);
            KitchenFreeStockSnapshot free = await KitchenFreeStock.ReadAsync(db, kitchenId, [.. group.Select(o => o.Id)], asOf, ct);
            if (!StockCovers(group, madeReady, linesByOrder, free))
            {
                continue;
            }

            foreach (ProductionOrder order in group)
            {
                order.MarkReady();
                madeReady.Add(order);
            }
        }
    }
#pragma warning restore AMS0002

    /// <summary>The one "stock covers" definition (R1): the kitchen's free stock (<see cref="KitchenFreeStock"/> - stock
    /// net of the saved Ready orders outside the group) minus the groups made Ready earlier in this pass (not saved yet),
    /// per product, against the group's own summed need.</summary>
    private static bool StockCovers(
        List<ProductionOrder> group, List<ProductionOrder> madeReady, Dictionary<Guid, List<ProductionOrderLine>> linesByOrder,
        KitchenFreeStockSnapshot freeStock)
    {
        Dictionary<Guid, decimal> reservedInPass = Sum(madeReady, linesByOrder);
        Dictionary<Guid, decimal> need = Sum(group, linesByOrder);

        foreach ((Guid productId, decimal qty) in need)
        {
            decimal free = freeStock.Free(productId) - reservedInPass.GetValueOrDefault(productId);
            if (free < qty)
            {
                return false;
            }
        }

        return true;
    }

    private static Dictionary<Guid, decimal> Sum(IEnumerable<ProductionOrder> orders, Dictionary<Guid, List<ProductionOrderLine>> linesByOrder)
    {
        Dictionary<Guid, decimal> totals = [];
        foreach (ProductionOrder order in orders)
        {
            if (!linesByOrder.TryGetValue(order.Id, out List<ProductionOrderLine>? lines))
            {
                continue;
            }

            foreach (ProductionOrderLine line in lines)
            {
                totals[line.ProductId] = totals.TryGetValue(line.ProductId, out decimal existing) ? existing + line.ActualQty : line.ActualQty;
            }
        }

        return totals;
    }
}
