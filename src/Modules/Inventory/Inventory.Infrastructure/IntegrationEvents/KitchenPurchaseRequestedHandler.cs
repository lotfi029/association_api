using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Inventory.Domain.Enums;
using Inventory.Domain.Purchasing;
using Kitchen.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Inventory.Infrastructure.IntegrationEvents;

/// <summary>
/// KV2-K6 (V3, BRD SU-4): the kitchen asked to buy what a production line is missing - a Draft PO into the kitchen store with
/// the id the kitchen pre-assigned, <c>Source = KitchenLine</c>, <c>ExternalRef*</c> = the line, the requested delivery date
/// and the estimate per line (the kitchen's V3 rate). Sending it is the approval (Inventory's normal PO flow).
/// <para>Idempotent: an existing PO with the event's id is a no-op (the inbox dedupes too). Never throws for a business
/// reason (the outbox would retry forever): an item that is gone is left out and logged; nothing at all → no PO.
/// Stages only - <c>InboxDedupeDecorator</c> owns the commit.</para>
/// <para><b>AMS0002 (Inventory non-handler list):</b> a system-authored inbox reaction with no caller to scope by.</para>
/// </summary>
internal sealed class KitchenPurchaseRequestedHandler(InventoryDbContext db, ILogger<KitchenPurchaseRequestedHandler> logger)
    : IIntegrationEventHandler<KitchenPurchaseRequested>
{
#pragma warning disable AMS0002 // system inbox reaction (see the class doc)
    public async Task HandleAsync(KitchenPurchaseRequested @event, CancellationToken ct)
    {
        if (@event.ProductionLineId is null && @event.ProductionRequestId is null || await db.PurchaseOrders.AnyAsync(p => p.Id == @event.PurchaseOrderId, ct))
        {
            return;
        }

        List<Guid> ids = [.. @event.Lines.Select(l => l.ProductId).Distinct()];
        Dictionary<Guid, Guid> uoms = await db.Items.Where(i => ids.Contains(i.Id) && i.IsActive).ToDictionaryAsync(i => i.Id, i => i.StockUomId, ct);
        List<KitchenPurchaseRequestedLine> lines = [.. @event.Lines.Where(l => l.Quantity > 0 && uoms.ContainsKey(l.ProductId))];
        if (lines.Count < @event.Lines.Count)
        {
            logger.LogWarning("Kitchen purchase {PurchaseOrderId}: {Count} line(s) left out (item missing or inactive)", @event.PurchaseOrderId, @event.Lines.Count - lines.Count);
        }

        if (lines.Count == 0)
        {
            return;
        }

        string number = await DocumentNumbering.NextAsync(db, "po_number_seq", "PO", 6, ct);
        // KD-2: a whole production request's purchase (one PO per request) is referenced by the request, not by one line.
        PurchaseOrder order = (@event.ProductionRequestId is { } requestId
                ? PurchaseOrder.Create(
                    @event.PurchaseOrderId, number, @event.StoreWarehouseId, null, PurchaseOrderSource.KitchenRequest, @event.KitchenId,
                    PurchaseOrder.KitchenRequestRefType, requestId, @event.ProductionRequestNumber, $"شراء مطبخ لطلب الإنتاج {@event.ProductionRequestNumber}", null)
                : PurchaseOrder.Create(
                    @event.PurchaseOrderId, number, @event.StoreWarehouseId, null, PurchaseOrderSource.KitchenLine, @event.KitchenId,
                    PurchaseOrder.KitchenLineRefType, @event.ProductionLineId, @event.ProductionLineNumber, $"شراء مطبخ لبند {@event.ProductionLineNumber}", null))
            .ValueOrThrow();
        order.StampSeason(@event.SeasonId);
        order.SetRequestedDeliveryDate(@event.RequestedDeliveryDate);
        db.PurchaseOrders.Add(order);
        foreach (KitchenPurchaseRequestedLine l in lines)
        {
            PurchaseOrderLine line = PurchaseOrderLine.Create(order.Id, l.ProductId, uoms[l.ProductId], 1m, l.Quantity, null).ValueOrThrow();
            line.SetEstimate(l.EstimatedUnitCost);
            db.PurchaseOrderLines.Add(line);
        }
    }
#pragma warning restore AMS0002
}
