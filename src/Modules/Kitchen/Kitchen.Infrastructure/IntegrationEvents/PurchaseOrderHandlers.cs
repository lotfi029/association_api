using BuildingBlocks.Events;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Inventory.Contracts.Kitchen;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kitchen.Infrastructure.IntegrationEvents;

/// <summary>
/// KV2-K6 (BRD SU-5, SU-6): a PO raised for a kitchen production line made progress - every purchase receipt (PR) against it is
/// reconciled into the line's <c>Received</c> movements (and <c>ReceiptCancelled</c> for a receipt cancelled in Inventory), the
/// material request's purchase quantities are updated, and readiness runs for the kitchen.
/// <para>Idempotent by construction: each receipt's movements are compared with what is already recorded for that document, so a
/// replay or a later event adds only the difference. Never throws for a business reason (the outbox would retry forever).
/// Stages only - the inbox decorator owns the transaction; the readiness lock is taken first.</para>
/// <para><b>AMS0002 (Kitchen non-handler list):</b> a system-authored inbox reaction - the PO names its own line.</para>
/// </summary>
internal sealed class PurchaseOrderReceivedHandler(
    KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, TimeProvider time, ILogger<PurchaseOrderReceivedHandler> logger)
    : IIntegrationEventHandler<PurchaseOrderReceived>
{
#pragma warning disable AMS0002 // system inbox reaction (see the class doc)
    public async Task HandleAsync(PurchaseOrderReceived @event, CancellationToken ct)
    {
        if (@event.KitchenLineId is null || @event.KitchenId is not { } kitchenId)
        {
            return;
        }

        await KitchenReadinessLock.AcquireAsync(db, kitchenId, ct);
        MaterialRequest? request = await db.MaterialRequests.FirstOrDefaultAsync(r => r.PurchaseOrderId == @event.PurchaseOrderId, ct);
        if (request?.LineId is not { } lineId)
        {
            logger.LogWarning("PO {PurchaseOrderId}: no kitchen material request carries it", @event.PurchaseOrderId);
            return;
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        // KV2-RV (15): a line no longer open doesn't keep a late receipt - it is released to shared stock at once.
        bool lineOpen = await db.ProductionLines.AnyAsync(
            l => l.Id == lineId && l.Status != ProductionLineStatus.Produced && l.Status != ProductionLineStatus.ClosedShort && l.Status != ProductionLineStatus.Cancelled, ct);
        IReadOnlyList<KitchenDocInfo> receipts = await stock.GetPurchaseReceiptsAsync(@event.PurchaseOrderId, ct);
        List<Guid> docIds = [.. receipts.Select(d => d.DocumentId)];
        var recorded = await db.LineMaterialMovements
            .Where(m => m.LineId == lineId && m.InvDocumentId != null && docIds.Contains(m.InvDocumentId.Value)
                && (m.Kind == LineMaterialKind.Received || m.Kind == LineMaterialKind.ReceiptCancelled))
            .Select(m => new { DocId = m.InvDocumentId!.Value, m.ItemId, m.Kind, m.Qty })
            .ToListAsync(ct);
        Dictionary<Guid, decimal> receivedByItem = [];
        foreach (KitchenDocInfo doc in receipts)
        {
            bool live = doc.Status == "Submitted";
            foreach (IGrouping<Guid, KitchenPostedLine> item in doc.Lines.GroupBy(l => l.ItemId))
            {
                decimal expected = live ? item.Sum(l => l.Qty) : 0;
                decimal rate = item.Sum(l => l.Qty) > 0 ? item.Sum(l => l.Value) / item.Sum(l => l.Qty) : 0;
                decimal have = recorded.Where(r => r.DocId == doc.DocumentId && r.ItemId == item.Key)
                    .Sum(r => r.Kind == LineMaterialKind.Received ? r.Qty : -r.Qty);
                decimal diff = expected - have;
                if (diff != 0)
                {
                    LineMaterialKind kind = diff > 0 ? LineMaterialKind.Received : LineMaterialKind.ReceiptCancelled;
                    db.LineMaterialMovements.Add(LineMaterialMovement.Create(
                        lineId, kitchenId, item.Key, kind, Math.Abs(diff), Math.Abs(diff) * rate, doc.DocumentId, doc.Number, "PurchaseOrder",
                        @event.PurchaseOrderId, now).Value!);
                    if (diff > 0 && !lineOpen)
                    {
                        db.LineMaterialMovements.Add(LineMaterialMovement.Create(
                            lineId, kitchenId, item.Key, LineMaterialKind.Released, diff, 0, doc.DocumentId, doc.Number, "PurchaseOrder",
                            @event.PurchaseOrderId, now).Value!);
                    }
                }

                receivedByItem[item.Key] = receivedByItem.GetValueOrDefault(item.Key) + expected;
            }
        }

        List<MaterialRequestLine> rows = await db.MaterialRequestLines.Where(l => l.RequestId == request.Id).ToListAsync(ct);
        foreach (MaterialRequestLine row in rows.Where(r => r.PurchaseQty > 0))
        {
            row.SetPurchaseReceived(receivedByItem.GetValueOrDefault(row.ItemId));
        }

        // A received (or cancelled) transfer is done even when it arrived short - the shortfall is transit loss on the ST.
        bool transferDone = request.TransferDocumentId is not { } transfer
            || (await stock.GetDocumentsAsync([transfer], ct)).FirstOrDefault()?.Status is "Submitted" or "Cancelled";
        request.SetFulfilment(complete: transferDone && (@event.IsFullyReceived || rows.All(r => r.PurchaseReceivedQty >= r.PurchaseQty)), any: receivedByItem.Values.Any(v => v > 0));
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, kitchenId, ct);
    }
#pragma warning restore AMS0002
}

/// <summary>KV2-K6: a kitchen line's PO was cancelled in Inventory - its purchase part is no longer on its way, so readiness runs
/// (the line goes back to AwaitingMaterials unless the store covers it). Stages only; the readiness lock first.</summary>
internal sealed class PurchaseOrderCancelledHandler(KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders)
    : IIntegrationEventHandler<PurchaseOrderCancelled>
{
#pragma warning disable AMS0002 // KV2-RV: system inbox reaction - the PO names its own request (Kitchen non-handler list)
    public async Task HandleAsync(PurchaseOrderCancelled @event, CancellationToken ct)
    {
        if (@event.KitchenLineId is null || @event.KitchenId is not { } kitchenId)
        {
            return;
        }

        await KitchenReadinessLock.AcquireAsync(db, kitchenId, ct);
        // KV2-RV (16): nothing more comes on this PO - the request is fulfilled as far as its transfer goes.
        if (await db.MaterialRequests.FirstOrDefaultAsync(r => r.PurchaseOrderId == @event.PurchaseOrderId, ct) is { } request)
        {
            bool transferDone = request.TransferDocumentId is not { } transfer
                || (await stock.GetDocumentsAsync([transfer], ct)).FirstOrDefault()?.Status is "Submitted" or "Cancelled";
            bool any = await db.MaterialRequestLines.AnyAsync(l => l.RequestId == request.Id && (l.ReceivedQty > 0 || l.PurchaseReceivedQty > 0), ct);
            request.SetFulfilment(complete: transferDone, any: any);
        }

        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, kitchenId, ct);
    }
#pragma warning restore AMS0002
}
