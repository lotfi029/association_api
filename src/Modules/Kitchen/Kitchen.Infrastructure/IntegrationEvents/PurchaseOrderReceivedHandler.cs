using BuildingBlocks;
using BuildingBlocks.Events;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure.Extras;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kitchen.Infrastructure.IntegrationEvents;

/// <summary>
/// SE-A2 (F3): the automatic top-up. A purchase order raised by a release is <b>fully</b> received → the kitchen
/// raises and submits a <c>TopUp</c> request for the purchased quantities (each capped at what the waiting
/// orders still need, <see cref="TopUpService.StillNeededAsync"/>), links it to the orders waiting on that
/// purchase, and moves them AwaitingPurchase → AwaitingMaterials (a system change - no employee in the history).
/// A partial receipt changes nothing; the orders wait. FIX-1 (A1): a PO closed short arrives as fully received
/// (<c>ClosedShort</c> = true) - the top-up is raised for what did arrive.
/// <para>
/// <b>FIX-1 (A2): readiness is refreshed before every return</b> - a PO that finishes (or goes back, C4) can be the last
/// thing orders were waiting on (e.g. the manual fallback already moved them to AwaitingMaterials while the PO was open),
/// so every path ends with <see cref="ProductionReadinessService.RefreshForKitchenAsync"/> for the event's kitchen.
/// </para>
/// <para>
/// <b>Idempotent three times over:</b> the inbox dedupes the event id; an existing TopUp for this purchase order
/// (any status) makes a replayed or re-published event a no-op; and the live-request index allows one live
/// TopUp per purchase order (a concurrent duplicate fails with 23505, is retried by the outbox, and the retry
/// finds the first one). Stages and saves inside <c>InboxDedupeDecorator</c>'s transaction.
/// </para>
/// <para><b>AMS0002-exempt, per-method</b>: a system-authored reaction to an Inventory event - no caller to scope
/// by (the <c>MaterialsIssuedToKitchenHandler</c> precedent).</para>
/// </summary>
internal sealed partial class PurchaseOrderReceivedHandler(
    KitchenDbContext db, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider, ILogger<PurchaseOrderReceivedHandler> logger)
    : IIntegrationEventHandler<PurchaseOrderReceived>
{
#pragma warning disable AMS0002 // system-authored reaction to an Inventory event - see class doc comment
    public async Task HandleAsync(PurchaseOrderReceived @event, CancellationToken ct)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        // KX (C5/C7, R1): a purchase raised by an extra is the extra's - found by its PO id (never in the order's own
        // PurchaseOrderId); loaded unlocked here only to find the kitchen.
        Guid? extraId = await db.ProductionExtras.AsNoTracking()
            .Where(e => e.PurchaseOrderId == @event.PurchaseOrderId).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
        Guid? kitchenId = @event.KitchenId
            ?? await db.ProductionExtras.AsNoTracking().Where(e => e.Id == extraId).Select(e => (Guid?)e.KitchenId).FirstOrDefaultAsync(ct)
            ?? await db.ProductionOrders.Where(o => o.PurchaseOrderId == @event.PurchaseOrderId).Select(o => (Guid?)o.KitchenId).FirstOrDefaultAsync(ct);

        if (kitchenId is { } lockKitchen)
        {
            // FIX-6 (n2, W2): the readiness lock is this handler's first write, so it and Produce always take it in the same order.
            await KitchenReadinessLock.AcquireAsync(db, lockKitchen, ct);
        }

        async Task RefreshAsync()
        {
            if (kitchenId is { } id)
            {
                await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, id, today, ct);
                await db.SaveChangesAsync(ct);
            }
        }

        if (extraId is { } extraOfPurchase)
        {
            if (@event.IsFullyReceived)
            {
                await ExtraPurchaseInbox.ReceivedAsync(db, purchaseOrders, extraOfPurchase, @event.PurchaseOrderId, @event.ClosedShort == true, today, ct);
            }

            await RefreshAsync();
            return;
        }

        if (!@event.IsFullyReceived)
        {
            await RefreshAsync();
            return;
        }

        if (await db.MaterialRequests.AnyAsync(r => r.Purpose == MaterialRequestPurpose.TopUp && r.SourcePurchaseOrderId == @event.PurchaseOrderId, ct))
        {
            await RefreshAsync();
            return;
        }

        List<ProductionOrder> waiting = await db.ProductionOrders
            .Where(o => o.PurchaseOrderId == @event.PurchaseOrderId && o.Status == ProductionOrderStatus.AwaitingPurchase)
            .OrderBy(o => o.Number)
            .ToListAsync(ct);
        if (waiting.Count == 0)
        {
            await RefreshAsync();
            return;
        }

        Guid planLineId = waiting[0].PlanLineId ?? Guid.Empty;
        Guid planId = await db.ProductionPlanLines.Where(l => l.Id == planLineId).Select(l => l.PlanId).FirstOrDefaultAsync(ct);
        if (planId == Guid.Empty)
        {
            // FIX-3 (F6): the top-up needs the plan; orders waiting on a purchase with no plan line can't get one - say so.
            LogNoPlanLine(logger, @event.PurchaseOrderId, string.Join(", ", waiting.Select(o => o.Number)));
            await RefreshAsync();
            return;
        }

        var received = (await purchaseOrders.GetLinesAsync(@event.PurchaseOrderId, ct))
            .GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.Sum(l => l.ReceivedQuantity));
        Dictionary<Guid, decimal> stillNeeded = await TopUpService.StillNeededAsync(
            db, waiting[0].KitchenId, [.. waiting.Select(o => o.Id)], today, ct);

        var quantities = received.ToDictionary(
            kv => kv.Key, kv => Math.Min(kv.Value, stillNeeded.GetValueOrDefault(kv.Key)));

        await TopUpService.ApplyAsync(db, purchaseOrders, waiting, planId, @event.PurchaseOrderId, quantities, bySystem: true, today, ct);
        await RefreshAsync();
    }
#pragma warning restore AMS0002

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "PurchaseOrderReceived {PurchaseOrderId}: the waiting orders ({Orders}) have no plan line - no top-up was raised; request their materials by hand.")]
    private static partial void LogNoPlanLine(ILogger logger, Guid purchaseOrderId, string orders);
}
