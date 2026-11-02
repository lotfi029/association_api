using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Inventory.Contracts;
using Inventory.Domain.Enums;
using Inventory.Domain.Purchasing;
using Kitchen.Contracts;
using Kitchen.Contracts.Events;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.IntegrationEvents;

/// <summary>
/// KS-A2 (P10): the kitchen asked for a purchase order for missing ingredients. Creates the Draft PO with
/// the Id the kitchen pre-assigned (the kitchen stored it on its orders and plan before the PO existed) and
/// the missing lines only; no supplier (the user picks one before Send - the catalogue's preferred
/// suppliers are suggested by the web); system actor (no employee). Idempotent twice over: the inbox
/// dedupes the event id, and an existing PO with that Id makes this a no-op even for a re-published event.
/// Stages its writes and never saves - <c>InboxDedupeDecorator</c> owns the commit (K5).
/// </summary>
internal sealed class KitchenPurchaseRequestedHandler(InventoryDbContext db, IKitchenSeasonReader seasons, IUnitCostEstimator estimator)
    : IIntegrationEventHandler<KitchenPurchaseRequested>
{
#pragma warning disable AMS0002 // system-authored reaction to an already-gated kitchen release (K6b precedent: MaterialsReturnedFromKitchenHandler) - no caller to scope by
    public async Task HandleAsync(KitchenPurchaseRequested @event, CancellationToken ct)
    {
        if (await db.PurchaseOrders.AnyAsync(p => p.Id == @event.PurchaseOrderId, ct))
        {
            return;
        }

        PurchaseOrderSource source = Enum.TryParse(@event.Source, out PurchaseOrderSource parsed) ? parsed : PurchaseOrderSource.KitchenMealCheck;
        string number = await DocumentNumbering.NextAsync(db, "po_number_seq", "PO", 6, ct);
        PurchaseOrder order = PurchaseOrder.Create(
            @event.PurchaseOrderId, number, @event.StoreWarehouseId, null, source, @event.KitchenId,
            @event.ProductionOrderId, @event.PlanId, @event.MealId, @event.Servings, null, null).ValueOrThrow();
        // SE-A1 (N4): the kitchen's Active season - system caller, so none means null, never a failure.
        order.StampSeason(await seasons.GetActiveSeasonIdAsync(@event.KitchenId, ct));
        db.PurchaseOrders.Add(order);

        List<KitchenPurchaseRequestedLine> lines = [.. @event.Lines.Where(l => l.Quantity > 0).GroupBy(l => l.ProductId)
            .Select(g => new KitchenPurchaseRequestedLine(g.Key, g.Sum(l => l.Quantity)))];

        // SE-A3 (§3 step 4, E4): each line carries its estimated unit cost.
        IReadOnlyDictionary<Guid, UnitCostEstimate> estimates = await estimator.EstimateAsync([.. lines.Select(l => l.ProductId)], ct);
        foreach (KitchenPurchaseRequestedLine line in lines)
        {
            PurchaseOrderLine poLine = PurchaseOrderLine.Create(order.Id, line.ProductId, line.Quantity, null).ValueOrThrow();
            poLine.SetEstimate(estimates.GetValueOrDefault(line.ProductId)?.UnitCost);
            db.PurchaseOrderLines.Add(poLine);
        }
    }
#pragma warning restore AMS0002
}
