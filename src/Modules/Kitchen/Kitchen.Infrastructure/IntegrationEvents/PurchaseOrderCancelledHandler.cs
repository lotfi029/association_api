using BuildingBlocks;
using BuildingBlocks.Events;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure.Extras;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.IntegrationEvents;

/// <summary>
/// FIX-1 (A2): a purchase order the kitchen waited on was cancelled in Inventory. Every order still pointing at it
/// drops the link (<see cref="ProductionOrder.DetachPurchase"/>): an AwaitingPurchase order goes back to
/// AwaitingMaterials with no PO (a system change, recorded in the history), an AwaitingMaterials one just loses the link;
/// the plan's own <c>PurchaseOrderId</c> is cleared; then the kitchen's readiness is refreshed. From there a re-request by
/// plan (its AwaitingMaterials orders with no open linked request) asks the store again.
/// <para>
/// Idempotent: the inbox dedupes the event id, and a replay finds no order still linked to the PO. Stages and saves
/// inside <c>InboxDedupeDecorator</c>'s transaction; registered by the same Scrutor scan as
/// <c>PurchaseOrderReceivedHandler</c> (<c>AddModuleIntegrationEvents</c> over this assembly).
/// </para>
/// <para><b>AMS0002-exempt, per-method</b>: a system-authored reaction to an Inventory event - no caller to scope by (the
/// <c>PurchaseOrderReceivedHandler</c> precedent). Listed in CLAUDE.md.</para>
/// </summary>
internal sealed class PurchaseOrderCancelledHandler(KitchenDbContext db, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
    : IIntegrationEventHandler<PurchaseOrderCancelled>
{
#pragma warning disable AMS0002 // system-authored reaction to an Inventory event - see class doc comment
    public async Task HandleAsync(PurchaseOrderCancelled @event, CancellationToken ct)
    {
        List<ProductionOrder> linked = await db.ProductionOrders
            .Where(o => o.PurchaseOrderId == @event.PurchaseOrderId
                && (o.Status == ProductionOrderStatus.AwaitingPurchase || o.Status == ProductionOrderStatus.AwaitingMaterials))
            .ToListAsync(ct);
        // KX (C5, R1): a cancelled purchase raised by an extra - found unlocked, locked after the readiness lock.
        var extraOfPurchase = await db.ProductionExtras.AsNoTracking()
            .Where(e => e.PurchaseOrderId == @event.PurchaseOrderId).Select(e => new { e.Id, e.KitchenId }).FirstOrDefaultAsync(ct);
        Guid? kitchenId = @event.KitchenId ?? extraOfPurchase?.KitchenId ?? linked.Select(o => (Guid?)o.KitchenId).FirstOrDefault();
        if (kitchenId is { } lockKitchen)
        {
            // FIX-6 (n2, W2): the readiness lock is this handler's first write, so it and Produce always take it in the same order.
            await KitchenReadinessLock.AcquireAsync(db, lockKitchen, ct);
        }

        if (extraOfPurchase is not null)
        {
            await ExtraPurchaseInbox.CancelledAsync(db, extraOfPurchase.Id, @event.PurchaseOrderId, ct);
        }

        foreach (ProductionOrder order in linked)
        {
            order.DetachPurchase("purchase order cancelled");
        }

        List<ProductionPlan> plans = await db.ProductionPlans.Where(p => p.PurchaseOrderId == @event.PurchaseOrderId).ToListAsync(ct);
        foreach (ProductionPlan plan in plans)
        {
            plan.UnlinkPurchaseOrder();
        }

        if (kitchenId is { } id)
        {
            await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, id, OrganizationCalendar.Today(timeProvider), ct);
        }

        await db.SaveChangesAsync(ct);
    }
#pragma warning restore AMS0002
}
