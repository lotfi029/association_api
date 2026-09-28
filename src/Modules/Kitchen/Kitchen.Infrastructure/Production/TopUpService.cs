using Inventory.Contracts;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Production;

/// <summary>
/// SE-A2 (F3/F4): what orders waiting for a purchase still need, and the TopUp request that asks the store for
/// it. Shared by the automatic top-up (<c>PurchaseOrderReceivedHandler</c>, inbox) and the manual fallback
/// (<c>request-materials</c>) - one computation, one request shape.
/// <para>
/// <b>Still needed</b>, per product: the orders' own lines (<c>ActualQty</c>) minus the kitchen's free stock
/// (non-expired stock minus what Ready orders outside this set reserve - R1's reservation), minus what is in
/// transit to the kitchen (Pending deliveries), minus the unissued remainder of the orders' own open linked
/// requests (the release's Initial request still to be issued). Never negative.
/// </para>
/// <para>
/// <b>AMS0002-exempt, per-method</b>: the inbox caller is system-authored and the fallback caller has already
/// passed its kitchen scope check; everything read belongs to the given orders' own kitchen.
/// </para>
/// </summary>
internal static class TopUpService
{
#pragma warning disable AMS0002 // system top-up / already-scoped fallback; reads only the orders' own kitchen - see class doc comment
    public static async Task<Dictionary<Guid, decimal>> StillNeededAsync(
        KitchenDbContext db, Guid kitchenId, IReadOnlyCollection<Guid> orderIds, DateOnly today, CancellationToken ct)
    {
        List<ProductionOrderLine> lines = await db.ProductionOrderLines.Where(l => orderIds.Contains(l.OrderId)).ToListAsync(ct);
        var need = lines.GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.Sum(l => l.ActualQty));
        Guid[] productIds = [.. need.Keys];

        var stock = (await db.KitchenStock
                .Where(s => s.KitchenId == kitchenId && productIds.Contains(s.ProductId) && s.Quantity > 0 && (s.ExpiryDate == null || s.ExpiryDate >= today))
                .Select(s => new { s.ProductId, s.Quantity })
                .ToListAsync(ct))
            .GroupBy(s => s.ProductId).ToDictionary(g => g.Key, g => g.Sum(s => s.Quantity));

        IQueryable<Guid> readyElsewhere = db.ProductionOrders
            .Where(o => o.KitchenId == kitchenId && o.Status == ProductionOrderStatus.Ready && !orderIds.Contains(o.Id))
            .Select(o => o.Id);
        var reserved = (await db.ProductionOrderLines
                .Where(l => readyElsewhere.Contains(l.OrderId) && productIds.Contains(l.ProductId))
                .Select(l => new { l.ProductId, l.ActualQty })
                .ToListAsync(ct))
            .GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.Sum(l => l.ActualQty));

        IQueryable<Guid> pendingDeliveries = db.KitchenDeliveries
            .Where(d => d.KitchenId == kitchenId && d.Status == KitchenDeliveryStatus.Pending)
            .Select(d => d.Id);
        var inTransit = (await db.KitchenDeliveryLines
                .Where(l => pendingDeliveries.Contains(l.DeliveryId) && productIds.Contains(l.ProductId))
                .Select(l => new { l.ProductId, l.IssuedQty })
                .ToListAsync(ct))
            .GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.Sum(l => l.IssuedQty));

        IQueryable<Guid> openLinked = db.ProductionOrderRequests
            .Where(l => orderIds.Contains(l.ProductionOrderId) && l.IsActive)
            .Join(db.MaterialRequests, l => l.MaterialRequestId, r => r.Id, (l, r) => r)
            .Where(r => r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyIssued)
            .Select(r => r.Id)
            .Distinct();
        var unissued = (await db.MaterialRequestLines
                .Where(l => openLinked.Contains(l.RequestId) && productIds.Contains(l.ProductId))
                .Select(l => new { l.ProductId, l.RequestedQty, l.IssuedQty })
                .ToListAsync(ct))
            .GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.Sum(l => Math.Max(0, l.RequestedQty - l.IssuedQty)));

        return need.ToDictionary(
            kv => kv.Key,
            kv => Math.Max(0, kv.Value
                - Math.Max(0, stock.GetValueOrDefault(kv.Key) - reserved.GetValueOrDefault(kv.Key))
                - inTransit.GetValueOrDefault(kv.Key)
                - unissued.GetValueOrDefault(kv.Key)));
    }
#pragma warning restore AMS0002

    /// <summary>Raises the TopUp request for <paramref name="quantities"/> (positive ones; none → no request),
    /// Submitted, linked to every order, and moves the orders AwaitingPurchase → AwaitingMaterials. Without a
    /// request the kitchen's readiness is refreshed (they may already be covered). The unique live-request index
    /// allows one live TopUp per purchase order; the caller decides what a 23505 means (the inbox retries, the
    /// fallback reports <c>Plan.ShortageRequestExists</c>).</summary>
#pragma warning disable AMS0002 // system top-up / already-scoped fallback; reads only the orders' own kitchen - see class doc comment
    public static async Task<MaterialRequest?> ApplyAsync(
        KitchenDbContext db, IPurchaseOrderDirectory purchaseOrders, IReadOnlyList<ProductionOrder> orders, Guid planId, Guid? purchaseOrderId,
        IReadOnlyDictionary<Guid, decimal> quantities, bool bySystem, DateOnly today, CancellationToken ct)
    {
        Guid kitchenId = orders[0].KitchenId;
        List<(Guid ProductId, decimal Qty)> lines = [.. quantities.Where(q => q.Value > 0).Select(q => (q.Key, q.Value))];

        MaterialRequest? request = null;
        if (lines.Count > 0)
        {
            DateOnly neededBy = await db.ProductionPlans.Where(p => p.Id == planId).Select(p => p.PlanDate).FirstAsync(ct);
            string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
            request = MaterialRequest.Create(number, kitchenId, neededBy, planId, MaterialRequestPurpose.TopUp, purchaseOrderId);
            request.Submit();
            db.MaterialRequests.Add(request);
            db.MaterialRequestLines.AddRange(lines.Select(l => MaterialRequestLine.Create(request.Id, l.ProductId, l.Qty)));
            db.ProductionOrderRequests.AddRange(orders.Select(o => ProductionOrderRequest.Create(o.Id, request.Id)));
        }

        string note = request is null ? "purchase received - nothing to request" : $"top-up {request.Number}";
        foreach (ProductionOrder order in orders)
        {
            order.AwaitMaterials(bySystem, note);
        }

        await db.SaveChangesAsync(ct);
        if (request is null)
        {
            await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, kitchenId, today, ct);
            await db.SaveChangesAsync(ct);
        }

        return request;
    }
#pragma warning restore AMS0002
}
