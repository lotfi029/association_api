using BuildingBlocks;
using BuildingBlocks.Events;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.IntegrationEvents;

/// <summary>
/// SE-A2 (F3): the automatic top-up. A purchase order raised by a release is <b>fully</b> received → the kitchen
/// raises and submits a <c>TopUp</c> request for the purchased quantities (each capped at what the waiting
/// orders still need, <see cref="TopUpService.StillNeededAsync"/>), links it to the orders waiting on that
/// purchase, and moves them AwaitingPurchase → AwaitingMaterials (a system change - no employee in the history).
/// A partial receipt changes nothing; the orders wait.
/// <para>
/// <b>Idempotent three times over:</b> the inbox dedupes the event id; an existing TopUp for this purchase order
/// (any status) makes a replayed or re-published event a no-op; and the live-request index allows one live
/// TopUp per purchase order (a concurrent duplicate fails with 23505, is retried by the outbox, and the retry
/// finds the first one). Stages and saves inside <c>InboxDedupeDecorator</c>'s transaction.
/// </para>
/// <para><b>AMS0002-exempt, per-method</b>: a system-authored reaction to an Inventory event - no caller to scope
/// by (the <c>MaterialsIssuedToKitchenHandler</c> precedent).</para>
/// </summary>
internal sealed class PurchaseOrderReceivedHandler(KitchenDbContext db, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
    : IIntegrationEventHandler<PurchaseOrderReceived>
{
#pragma warning disable AMS0002 // system-authored reaction to an Inventory event - see class doc comment
    public async Task HandleAsync(PurchaseOrderReceived @event, CancellationToken ct)
    {
        if (!@event.IsFullyReceived)
        {
            return;
        }

        if (await db.MaterialRequests.AnyAsync(r => r.Purpose == MaterialRequestPurpose.TopUp && r.SourcePurchaseOrderId == @event.PurchaseOrderId, ct))
        {
            return;
        }

        List<ProductionOrder> waiting = await db.ProductionOrders
            .Where(o => o.PurchaseOrderId == @event.PurchaseOrderId && o.Status == ProductionOrderStatus.AwaitingPurchase)
            .OrderBy(o => o.Number)
            .ToListAsync(ct);
        if (waiting.Count == 0)
        {
            return;
        }

        Guid planLineId = waiting[0].PlanLineId ?? Guid.Empty;
        Guid planId = await db.ProductionPlanLines.Where(l => l.Id == planLineId).Select(l => l.PlanId).FirstOrDefaultAsync(ct);
        if (planId == Guid.Empty)
        {
            return;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        var received = (await purchaseOrders.GetLinesAsync(@event.PurchaseOrderId, ct))
            .GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.Sum(l => l.ReceivedQuantity));
        Dictionary<Guid, decimal> stillNeeded = await TopUpService.StillNeededAsync(
            db, waiting[0].KitchenId, [.. waiting.Select(o => o.Id)], today, ct);

        var quantities = received.ToDictionary(
            kv => kv.Key, kv => Math.Min(kv.Value, stillNeeded.GetValueOrDefault(kv.Key)));

        await TopUpService.ApplyAsync(db, purchaseOrders, waiting, planId, @event.PurchaseOrderId, quantities, bySystem: true, today, ct);
    }
#pragma warning restore AMS0002
}
