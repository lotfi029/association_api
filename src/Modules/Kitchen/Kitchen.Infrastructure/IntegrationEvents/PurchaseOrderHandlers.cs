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
        // PWK (D1): no kitchens - the PO's own material requests decide whether the kitchen cares.
        if (!await db.MaterialRequests.AnyAsync(r => r.PurchaseOrderId == @event.PurchaseOrderId, ct))
        {
            return;
        }

        await KitchenReadinessLock.AcquireAsync(db, ct);
        // KD-2: one PO may serve several material requests (a production request's approval buys for all its lines at once).
        List<MaterialRequest> requests = await db.MaterialRequests
            .Where(r => r.PurchaseOrderId == @event.PurchaseOrderId && r.LineId != null).OrderBy(r => r.Number).ToListAsync(ct);
        if (requests.Count == 0)
        {
            if (@event.KitchenLineId is not null)
            {
                logger.LogWarning("PO {PurchaseOrderId}: no kitchen material request carries it", @event.PurchaseOrderId);
            }

            return;
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        List<Guid> requestIds = [.. requests.Select(r => r.Id)];
        List<Guid> lineIds = [.. requests.Select(r => r.LineId!.Value).Distinct()];
        // KV2-RV (15): a line no longer open (or a request cancelled) doesn't keep a late receipt - it is released to shared stock.
        HashSet<Guid> openLines = [.. await db.ProductionLines.Where(
                l => lineIds.Contains(l.Id) && l.Status != ProductionLineStatus.Produced && l.Status != ProductionLineStatus.ClosedShort && l.Status != ProductionLineStatus.Cancelled)
            .Select(l => l.Id).ToListAsync(ct)];
        List<MaterialRequestLine> rows = await db.MaterialRequestLines.Where(l => requestIds.Contains(l.RequestId)).ToListAsync(ct);
        var byId = requests.ToDictionary(r => r.Id);
        // The rows that bought each item, in request number order. PNK: each row takes at most what it bought - a surplus stays
        // in the kitchen store as shared stock (owner plan 2026-12-04: "the need goes to the line, the surplus to the store").
        var buyers = rows.Where(r => r.PurchaseQty > 0)
            .GroupBy(r => r.ItemId)
            .ToDictionary(g => g.Key, g => g.OrderBy(r => byId[r.RequestId].Number).ToList());
        IReadOnlyList<KitchenDocInfo> receipts = [.. (await stock.GetPurchaseReceiptsAsync(@event.PurchaseOrderId, ct)).OrderBy(d => d.Number)];
        List<Guid> docIds = [.. receipts.Select(d => d.DocumentId)];
        var recorded = await db.LineMaterialMovements
            .Where(m => lineIds.Contains(m.LineId) && m.InvDocumentId != null && docIds.Contains(m.InvDocumentId.Value)
                && (m.Kind == LineMaterialKind.Received || m.Kind == LineMaterialKind.ReceiptCancelled))
            .Select(m => new { m.LineId, DocId = m.InvDocumentId!.Value, m.ItemId, m.Kind, m.Qty })
            .ToListAsync(ct);
        Dictionary<Guid, decimal> filled = [];
        foreach (KitchenDocInfo doc in receipts)
        {
            bool live = doc.Status == "Submitted";
            foreach (IGrouping<Guid, KitchenPostedLine> item in doc.Lines.GroupBy(l => l.ItemId))
            {
                if (!buyers.TryGetValue(item.Key, out List<MaterialRequestLine>? itemRows))
                {
                    continue;
                }

                decimal total = item.Sum(l => l.Qty);
                decimal rate = total > 0 ? item.Sum(l => l.Value) / total : 0;
                // Fill the rows in order up to what each bought; any excess stays shared.
                decimal left = live ? total : 0;
                Dictionary<MaterialRequestLine, decimal> share = [];
                for (int i = 0; i < itemRows.Count; i++)
                {
                    MaterialRequestLine row = itemRows[i];
                    decimal room = Math.Max(0, row.PurchaseQty - filled.GetValueOrDefault(row.Id));
                    decimal take = Math.Min(left, room);
                    share[row] = take;
                    filled[row.Id] = filled.GetValueOrDefault(row.Id) + take;
                    left -= take;
                }

                foreach (IGrouping<Guid, KeyValuePair<MaterialRequestLine, decimal>> perLine in share.GroupBy(kv => byId[kv.Key.RequestId].LineId!.Value))
                {
                    Guid lineId = perLine.Key;
                    decimal expected = perLine.Sum(kv => kv.Value);
                    decimal have = recorded.Where(r => r.LineId == lineId && r.DocId == doc.DocumentId && r.ItemId == item.Key)
                        .Sum(r => r.Kind == LineMaterialKind.Received ? r.Qty : -r.Qty);
                    decimal diff = expected - have;
                    if (diff == 0)
                    {
                        continue;
                    }

                    MaterialRequest owner = byId[perLine.First().Key.RequestId];
                    LineMaterialKind kind = diff > 0 ? LineMaterialKind.Received : LineMaterialKind.ReceiptCancelled;
                    db.LineMaterialMovements.Add(LineMaterialMovement.Create(
                        lineId, item.Key, kind, Math.Abs(diff), Math.Abs(diff) * rate, doc.DocumentId, doc.Number, "PurchaseOrder",
                        @event.PurchaseOrderId, now).Value!);
                    if (diff > 0 && (!openLines.Contains(lineId) || owner.Status == MaterialRequestStatus.Cancelled))
                    {
                        db.LineMaterialMovements.Add(LineMaterialMovement.Create(
                            lineId, item.Key, LineMaterialKind.Released, diff, 0, doc.DocumentId, doc.Number, "PurchaseOrder",
                            @event.PurchaseOrderId, now).Value!);
                    }
                }
            }
        }

        foreach (MaterialRequestLine row in rows.Where(r => r.PurchaseQty > 0))
        {
            row.SetPurchaseReceived(filled.GetValueOrDefault(row.Id));
        }

        var transferStatus = (await stock.GetDocumentsAsync(
                [.. requests.Where(r => r.TransferDocumentId != null).Select(r => r.TransferDocumentId!.Value).Distinct()], ct))
            .ToDictionary(d => d.DocumentId, d => d.Status);
        foreach (MaterialRequest request in requests.Where(r => r.Status != MaterialRequestStatus.Cancelled))
        {
            List<MaterialRequestLine> own = [.. rows.Where(r => r.RequestId == request.Id)];
            // A received (or cancelled) transfer is done even when it arrived short - the shortfall is transit loss on the ST.
            bool transferDone = request.TransferDocumentId is not { } transfer
                || transferStatus.GetValueOrDefault(transfer) is "Submitted" or "Cancelled";
            request.SetFulfilment(
                complete: transferDone && (@event.IsFullyReceived || own.All(r => r.PurchaseReceivedQty >= r.PurchaseQty)),
                any: own.Any(r => r.PurchaseReceivedQty > 0 || r.ReceivedQty > 0));
        }

        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, ct);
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
        if (!await db.MaterialRequests.AnyAsync(r => r.PurchaseOrderId == @event.PurchaseOrderId, ct))
        {
            return;
        }

        await KitchenReadinessLock.AcquireAsync(db, ct);
        List<MaterialRequest> requests = await db.MaterialRequests
            .Where(r => r.PurchaseOrderId == @event.PurchaseOrderId && r.Status != MaterialRequestStatus.Cancelled).ToListAsync(ct);
        // KV2-RV (16): nothing more comes on this PO - each request is fulfilled as far as its transfer goes (KD-2: a PO may
        // serve several requests).
        foreach (MaterialRequest request in requests)
        {
            bool transferDone = request.TransferDocumentId is not { } transfer
                || (await stock.GetDocumentsAsync([transfer], ct)).FirstOrDefault()?.Status is "Submitted" or "Cancelled";
            bool any = await db.MaterialRequestLines.AnyAsync(l => l.RequestId == request.Id && (l.ReceivedQty > 0 || l.PurchaseReceivedQty > 0), ct);
            request.SetFulfilment(complete: transferDone, any: any);
        }

        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, ct);
    }
#pragma warning restore AMS0002
}
