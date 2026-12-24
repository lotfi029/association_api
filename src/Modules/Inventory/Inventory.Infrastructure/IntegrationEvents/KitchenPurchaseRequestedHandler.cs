using BuildingBlocks.Events;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using Inventory.Domain.Enums;
using Inventory.Domain.Purchasing;
using Kitchen.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Infrastructure.IntegrationEvents;

/// <summary>
/// KV2-K6 (V3, BRD SU-4): the kitchen asked to buy what a production line is missing - a Draft PO into the chosen destination (the kitchen store or a warehouse, D8) with
/// the id the kitchen pre-assigned, <c>Source = KitchenLine</c>, <c>ExternalRef*</c> = the line (no id or number when the order serves several
/// lines: their material requests carry the order's id), the requested delivery date and the estimate per line (the kitchen's V3 rate). Sending it is the approval (Inventory's normal PO flow).
/// <para>Idempotent: an existing PO with the event's id is a no-op (the inbox dedupes too). Never throws for a business
/// reason (the outbox would retry forever): an item that is gone is left out; nothing at all → no PO. REVIEW-2026-12 (H2): every
/// line left out goes back to the kitchen as <see cref="KitchenPurchaseLinesNotOrdered"/>, so it stops waiting on it.
/// Stages only - <c>InboxDedupeDecorator</c> owns the commit.</para>
/// <para><b>AMS0002 (Inventory non-handler list):</b> a system-authored inbox reaction with no caller to scope by.</para>
/// </summary>
internal sealed class KitchenPurchaseRequestedHandler(InventoryDbContext db, TimeProvider time, ILogger<KitchenPurchaseRequestedHandler> logger)
    : IIntegrationEventHandler<KitchenPurchaseRequested>
{
#pragma warning disable AMS0002 // system inbox reaction (see the class doc)
    public async Task HandleAsync(KitchenPurchaseRequested @event, CancellationToken ct)
    {
        // Only the retired senders (meal check, plan release, extras) name neither a line nor a request. An order for several lines
        // names none either, but its source is KitchenLine: dropping it would leave those lines waiting for an order nobody made.
        if (@event.ProductionLineId is null && @event.ProductionRequestId is null && @event.Source != nameof(PurchaseOrderSource.KitchenLine))
        {
            logger.LogWarning("Kitchen purchase {PurchaseOrderId}: no order made, its source {Source} is retired", @event.PurchaseOrderId, @event.Source);
            return;
        }

        await PurchaseOrderLock.LockAsync(db, @event.PurchaseOrderId, ct); // KLF (M4)
        PurchaseOrder? existing = await db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == @event.PurchaseOrderId, ct);
        if (existing is not null)
        {
            if (@event.AppendToExisting == true)
            {
                await AppendAsync(existing, @event, ct);
            }

            return;
        }

        List<Guid> ids = [.. @event.Lines.Select(l => l.ProductId).Distinct()];
        Dictionary<Guid, Guid> uoms = await db.Items.Where(i => ids.Contains(i.Id) && i.IsActive).ToDictionaryAsync(i => i.Id, i => i.StockUomId, ct);
        List<KitchenPurchaseRequestedLine> lines = [.. @event.Lines.Where(l => l.Quantity > 0 && uoms.ContainsKey(l.ProductId))];
        if (lines.Count < @event.Lines.Count)
        {
            logger.LogWarning("Kitchen purchase {PurchaseOrderId}: {Count} line(s) left out (item missing or inactive)", @event.PurchaseOrderId, @event.Lines.Count - lines.Count);
            NotOrdered(@event, [.. @event.Lines.Where(l => l.Quantity > 0 && !uoms.ContainsKey(l.ProductId))], KitchenPurchaseNotOrderedReasons.ItemInactive);
        }

        if (lines.Count == 0)
        {
            return;
        }

        string number = await DocumentNumbering.NextAsync(db, "po_number_seq", "PO", 6, ct);
        // KD-2: a whole production request's purchase (one PO per request) is referenced by the request, not by one line.
        PurchaseOrder order = (@event.ProductionRequestId is { } requestId
                ? PurchaseOrder.Create(
                    @event.PurchaseOrderId, number, @event.StoreWarehouseId, @event.SupplierId, PurchaseOrderSource.KitchenRequest,
                    PurchaseOrder.KitchenRequestRefType, requestId, @event.ProductionRequestNumber, $"شراء مطبخ لطلب الإنتاج {@event.ProductionRequestNumber}", @event.RequestedByEmployeeId)
                : PurchaseOrder.Create( // KL-A3: the supplier and the notes the kitchen chose
                    @event.PurchaseOrderId, number, @event.StoreWarehouseId, @event.SupplierId, PurchaseOrderSource.KitchenLine,
                    PurchaseOrder.KitchenLineRefType, @event.ProductionLineId, @event.ProductionLineNumber,
                    @event.Notes ?? (@event.ProductionLineNumber is null ? "شراء مطبخ" : $"شراء مطبخ لبند {@event.ProductionLineNumber}"), @event.RequestedByEmployeeId))
            .ValueOrThrow();
        order.SetFund(@event.FundId); // D8: the fund chosen on the line's PO
        order.SetRequestedDeliveryDate(@event.RequestedDeliveryDate);
        db.PurchaseOrders.Add(order);
        foreach (KitchenPurchaseRequestedLine l in lines)
        {
            PurchaseOrderLine line = PurchaseOrderLine.Create(order.Id, l.ProductId, uoms[l.ProductId], 1m, l.Quantity, null).ValueOrThrow();
            line.SetEstimate(l.EstimatedUnitCost);
            db.PurchaseOrderLines.Add(line);
        }

        SendNowIfAsked(order, @event);
    }

    /// <summary>APPROVALS-REMOVED: the kitchen's «إرسال الآن» sends the order in the same step (Draft → Sent), with the seeded
    /// «الجمعية» when no supplier was chosen. There is no finance approval any more.</summary>
    private static void SendNowIfAsked(PurchaseOrder order, KitchenPurchaseRequested @event)
    {
        if (@event.SendForApproval != true || @event.RequestedByEmployeeId is not { } by || order.Status != PurchaseOrderStatus.Draft)
        {
            return;
        }

        if (order.SupplierId is null)
        {
            order.UpdateHeader(order.WarehouseId, SystemSuppliers.Association, order.Notes);
        }

        order.Send(by, @event.OccurredAtUtc.UtcDateTime);
    }

    /// <summary>KPW (owner decision 3): the kitchen added lines to one of its Draft POs - each item's quantity is added to its
    /// stock-unit line (or a new line). A PO that is no longer a Draft of the same store is left alone and logged: the kitchen's
    /// rows then wait on nothing, so the line can be bought for again.</summary>
    private async Task AppendAsync(PurchaseOrder order, KitchenPurchaseRequested @event, CancellationToken ct)
    {
        if (order.Status != PurchaseOrderStatus.Draft || order.WarehouseId != @event.StoreWarehouseId)
        {
            logger.LogWarning("Kitchen purchase {PurchaseOrderId}: lines not added, the order is no longer a draft of that warehouse", order.Id);
            NotOrdered(@event, [.. @event.Lines.Where(l => l.Quantity > 0)], KitchenPurchaseNotOrderedReasons.OrderNotDraft);
            return;
        }

        List<Guid> ids = [.. @event.Lines.Select(l => l.ProductId).Distinct()];
        Dictionary<Guid, Guid> uoms = await db.Items.Where(i => ids.Contains(i.Id) && i.IsActive).ToDictionaryAsync(i => i.Id, i => i.StockUomId, ct);
        NotOrdered(@event, [.. @event.Lines.Where(l => l.Quantity > 0 && !uoms.ContainsKey(l.ProductId))], KitchenPurchaseNotOrderedReasons.ItemInactive);
        List<PurchaseOrderLine> current = await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == order.Id).ToListAsync(ct);
        foreach (KitchenPurchaseRequestedLine l in @event.Lines.Where(l => l.Quantity > 0 && uoms.ContainsKey(l.ProductId)))
        {
            PurchaseOrderLine? same = current.FirstOrDefault(c => c.ProductId == l.ProductId && c.UomId == uoms[l.ProductId]);
            if (same is not null)
            {
                same.Update(same.Quantity + l.Quantity, same.Notes).ThrowIfFailed();
                continue;
            }

            PurchaseOrderLine line = PurchaseOrderLine.Create(order.Id, l.ProductId, uoms[l.ProductId], 1m, l.Quantity, null).ValueOrThrow();
            line.SetEstimate(l.EstimatedUnitCost);
            db.PurchaseOrderLines.Add(line);
        }

        if (@event.SupplierId is { } supplierId && order.SupplierId is null)
        {
            order.UpdateHeader(order.WarehouseId, supplierId, order.Notes);
        }

        order.MarkLinesChanged();
        SendNowIfAsked(order, @event);
    }
#pragma warning restore AMS0002

    /// <summary>REVIEW-2026-12 (H2): tells the kitchen which of its lines are on no purchase order, and why.</summary>
    private void NotOrdered(KitchenPurchaseRequested @event, IReadOnlyList<KitchenPurchaseRequestedLine> lines, string reason)
    {
        if (lines.Count == 0)
        {
            return;
        }

        db.Outbox().Enqueue(new KitchenPurchaseLinesNotOrdered(
            Guid.CreateVersion7(), time.GetUtcNow(), @event.PurchaseOrderId,
            [.. lines.Select(l => new KitchenPurchaseLineNotOrdered(l.ProductId, l.Quantity, reason))]));
    }
}
