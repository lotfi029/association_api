using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure;

/// <summary>
/// KW-A (K5). Moves plan-released production orders between AwaitingMaterials, Ready and
/// MaterialsRejected as their materials arrive, are rejected, or a request is closed short. One place,
/// called from every handler that can change readiness: <c>ReceiveKitchenDelivery</c>,
/// <c>CloseMaterialRequest</c>, <c>RejectMaterialRequest</c>, <c>MaterialsIssuedToKitchenHandler</c>,
/// plus release and re-request for the no-request group.
/// <para>
/// <b>Location.</b> Infrastructure, beside <c>KitchenStockEngine</c>: <c>MaterialsIssuedToKitchenHandler</c>
/// lives here, and <c>Kitchen.Application.csproj</c> references <c>Kitchen.Infrastructure.csproj</c> -
/// never the reverse - so Application code can call this class but this class cannot live in
/// Application and still be reachable from the inbox handler.
/// </para>
/// <para>
/// <b>Flush first.</b> Both entry points call <c>SaveChangesAsync</c> before reading, so the caller's
/// pending changes (a delivery just marked Received, a request just rejected or closed) are visible to
/// the queries below. Every caller runs inside <c>DomainEventDispatchDecorator</c> or
/// <c>InboxDedupeDecorator</c>'s own transaction, so the flush commits nothing on its own. Domain
/// events are dispatched once, after the handler returns; <c>Outbox().Enqueue</c> stages a single row
/// that the first save inserts - a second save writes neither again. The audit interceptor writes one
/// row per save for each changed <c>IAuditable</c> entity, so an entity changed both before and after
/// the flush gets two audit rows (documented, accepted).
/// </para>
/// <para>
/// <b>"Stock covers" (R1).</b> Available = kitchen stock with <c>Quantity &gt; 0</c> and expiry null or
/// on/after today (the Produce definition), MINUS the summed lines of Ready orders outside the group
/// being checked (a reservation), compared per product with the summed <c>ActualQty</c> of the group's
/// AwaitingMaterials and Ready orders. Groups are the orders sharing one <c>MaterialRequestId</c>,
/// checked oldest request first (<c>CreatedAtUtc</c>, then id), the no-request group last; a group made
/// Ready earlier in the same pass is reserved for the later groups - so one stock never makes two
/// plans Ready. S1: nothing is ever demoted from Ready here.
/// </para>
/// <para>
/// <b>AMS0002-exempt, per-method</b>: reads kitchen-scoped sets with no scope gate - every caller has
/// already passed its own kitchen scope check (or is the system-authored inbox handler / Inventory's
/// org-wide reject), the same shape as <c>KitchenStockEngine</c>. Kitchen's non-handler-helper list
/// in CLAUDE.md names this class.
/// </para>
/// </summary>
internal static class ProductionReadinessService
{
    /// <summary>The request's own outcome: Rejected → its AwaitingMaterials orders become
    /// MaterialsRejected; Issued or Closed → the kitchen pass decides Ready (it checks this request's
    /// group in its proper order, with the reservation).</summary>
#pragma warning disable AMS0002 // readiness helper - every caller already scope-checked or is system-authored; see class doc comment
    public static async Task RefreshForRequestAsync(KitchenDbContext db, Guid requestId, DateOnly today, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);

        MaterialRequest? request = await db.MaterialRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (request is null)
        {
            return;
        }

        if (request.Status == MaterialRequestStatus.Rejected)
        {
            List<ProductionOrder> waiting = await db.ProductionOrders
                .Where(o => o.MaterialRequestId == requestId && o.Status == ProductionOrderStatus.AwaitingMaterials)
                .ToListAsync(ct);
            foreach (ProductionOrder order in waiting)
            {
                order.MarkMaterialsRejected();
            }

            return;
        }

        if (request.Status is MaterialRequestStatus.Issued or MaterialRequestStatus.Closed)
        {
            await RefreshForKitchenAsync(db, request.KitchenId, today, ct);
        }
    }
#pragma warning restore AMS0002

    /// <summary>Every request group among the kitchen's AwaitingMaterials orders, in R1's order; the
    /// no-request group gets the stock check only.</summary>
#pragma warning disable AMS0002 // readiness helper - every caller already scope-checked or is system-authored; see class doc comment
    public static async Task RefreshForKitchenAsync(KitchenDbContext db, Guid kitchenId, DateOnly today, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);

        List<ProductionOrder> orders = await db.ProductionOrders
            .Where(o => o.KitchenId == kitchenId
                && (o.Status == ProductionOrderStatus.AwaitingMaterials || o.Status == ProductionOrderStatus.Ready))
            .ToListAsync(ct);
        if (!orders.Any(o => o.Status == ProductionOrderStatus.AwaitingMaterials))
        {
            return;
        }

        Guid[] orderIds = [.. orders.Select(o => o.Id)];
        var linesByOrder = (await db.ProductionOrderLines
                .Where(l => orderIds.Contains(l.OrderId))
                .ToListAsync(ct))
            .GroupBy(l => l.OrderId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var available = (await db.KitchenStock
                .Where(s => s.KitchenId == kitchenId && s.Quantity > 0 && (s.ExpiryDate == null || s.ExpiryDate >= today))
                .Select(s => new { s.ProductId, s.Quantity })
                .ToListAsync(ct))
            .GroupBy(s => s.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Quantity));

        Guid[] requestIds = [.. orders.Where(o => o.MaterialRequestId is not null).Select(o => o.MaterialRequestId!.Value).Distinct()];
        List<MaterialRequest> requests = await db.MaterialRequests.Where(r => requestIds.Contains(r.Id)).ToListAsync(ct);
        HashSet<Guid> requestsWithPendingDelivery = [.. await db.KitchenDeliveries
            .Where(d => d.RequestId != null && requestIds.Contains(d.RequestId.Value) && d.Status == KitchenDeliveryStatus.Pending)
            .Select(d => d.RequestId!.Value)
            .Distinct()
            .ToListAsync(ct)];

        // R1 group order: oldest request first, the no-request group last.
        List<Guid?> groupOrder =
        [
            .. requests.OrderBy(r => r.CreatedAtUtc).ThenBy(r => r.Id).Select(r => (Guid?)r.Id),
            null,
        ];

        foreach (Guid? groupKey in groupOrder)
        {
            List<ProductionOrder> group = [.. orders.Where(o => o.MaterialRequestId == groupKey)];
            List<ProductionOrder> waiting = [.. group.Where(o => o.Status == ProductionOrderStatus.AwaitingMaterials)];
            if (waiting.Count == 0)
            {
                continue;
            }

            if (groupKey is { } requestId)
            {
                MaterialRequest request = requests.First(r => r.Id == requestId);
                bool materialsIn = request.Status is MaterialRequestStatus.Issued or MaterialRequestStatus.Closed;
                if (!materialsIn || requestsWithPendingDelivery.Contains(requestId))
                {
                    continue;
                }
            }

            if (!StockCovers(group, orders, linesByOrder, available))
            {
                continue;
            }

            foreach (ProductionOrder order in waiting)
            {
                order.MarkReady();
            }
        }
    }
#pragma warning restore AMS0002

    /// <summary>The one "stock covers" definition (R1): available minus the lines of Ready orders
    /// OUTSIDE the group, per product, against the group's own summed need.</summary>
    private static bool StockCovers(
        List<ProductionOrder> group, List<ProductionOrder> allOrders, Dictionary<Guid, List<ProductionOrderLine>> linesByOrder,
        Dictionary<Guid, decimal> available)
    {
        HashSet<Guid> groupIds = [.. group.Select(o => o.Id)];

        Dictionary<Guid, decimal> reserved = Sum(allOrders.Where(o => o.Status == ProductionOrderStatus.Ready && !groupIds.Contains(o.Id)), linesByOrder);
        Dictionary<Guid, decimal> need = Sum(group, linesByOrder);

        foreach ((Guid productId, decimal qty) in need)
        {
            decimal free = (available.TryGetValue(productId, out decimal a) ? a : 0) - (reserved.TryGetValue(productId, out decimal r) ? r : 0);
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
