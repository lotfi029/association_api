using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts.Events;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Endpoints;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kitchen.Infrastructure.IntegrationEvents;

/// <summary>Marks the lines whose order was cancelled or came short (association_docs#301). Readiness runs after it and takes the mark off
/// a line that has nothing left to buy, as it does later when its materials are ordered or come another way. Under the readiness lock.</summary>
internal static class PurchaseCutShort
{
    public static async Task MarkAsync(KitchenDbContext db, HashSet<Guid> lineIds, DateTime now, CancellationToken ct)
    {
        foreach (ProductionLine line in lineIds.Count == 0 ? [] : await db.ProductionLines.Where(l => lineIds.Contains(l.Id)).ToListAsync(ct))
        {
            line.MarkPurchaseCutShort(now);
        }
    }
}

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
                    decimal room = Math.Max(0, row.PurchaseQty - row.PurchaseNotOrderedQty - filled.GetValueOrDefault(row.Id));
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
        HashSet<Guid> cutShort = [];
        foreach (MaterialRequest request in requests.Where(r => r.Status != MaterialRequestStatus.Cancelled))
        {
            List<MaterialRequestLine> own = [.. rows.Where(r => r.RequestId == request.Id)];
            // A received (or cancelled) transfer is done even when it arrived short - the shortfall is transit loss on the ST.
            bool transferDone = request.TransferDocumentId is not { } transfer
                || transferStatus.GetValueOrDefault(transfer) is "Submitted" or "Cancelled";
            // The order brings nothing more, and not all that was bought came: closed short, or received after it was made smaller.
            if (@event.IsFullyReceived && own.Any(r => r.PurchaseOpenQty > 0))
            {
                cutShort.Add(request.LineId!.Value);
            }

            request.SetFulfilment(
                complete: transferDone && (@event.IsFullyReceived || own.All(r => r.PurchaseOpenQty == 0)),
                any: own.Any(r => r.PurchaseReceivedQty > 0 || r.ReceivedQty > 0));
        }

        await PurchaseCutShort.MarkAsync(db, cutShort, now, ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, ct);
    }
}

/// <summary>KV2-K6: a kitchen line's PO was cancelled in Inventory - its purchase part is no longer on its way, so readiness runs
/// (the line goes back to AwaitingMaterials unless the store covers it). Stages only; the readiness lock first.</summary>
internal sealed class PurchaseOrderCancelledHandler(KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, TimeProvider time)
    : IIntegrationEventHandler<PurchaseOrderCancelled>
{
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

        await PurchaseCutShort.MarkAsync(db, [.. requests.Where(r => r.LineId is not null).Select(r => r.LineId!.Value)], time.GetUtcNow().UtcDateTime, ct);

        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, ct);
    }
}

/// <summary>REVIEW-2026-12 (H2): Inventory could not put some kitchen purchase lines on the order (the item is inactive, or the
/// order was no longer a Draft to add to). Those quantities are marked not ordered on the material request rows - newest request
/// first, the one that asked - so they stop counting as on their way; a request left with nothing to wait for is rejected with
/// the reason (nothing arrived) or settled. Readiness runs, so the line can be bought for again. Never throws for a business
/// reason; the readiness lock first. Stages only.</summary>
internal sealed class KitchenPurchaseLinesNotOrderedHandler(KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, TimeProvider time)
    : IIntegrationEventHandler<KitchenPurchaseLinesNotOrdered>
{
    public async Task HandleAsync(KitchenPurchaseLinesNotOrdered @event, CancellationToken ct)
    {
        if (!await db.MaterialRequests.AnyAsync(r => r.PurchaseOrderId == @event.PurchaseOrderId, ct))
        {
            return;
        }

        await KitchenReadinessLock.AcquireAsync(db, ct);
        List<MaterialRequest> requests = await db.MaterialRequests
            .Where(r => r.PurchaseOrderId == @event.PurchaseOrderId
                && (r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled))
            .OrderByDescending(r => r.Number).ToListAsync(ct);
        List<Guid> requestIds = [.. requests.Select(r => r.Id)];
        List<MaterialRequestLine> rows = await db.MaterialRequestLines.Where(l => requestIds.Contains(l.RequestId)).ToListAsync(ct);
        var order = requests.Select((r, i) => (r.Id, i)).ToDictionary(x => x.Id, x => x.i);
        HashSet<Guid> touched = [];
        foreach (KitchenPurchaseLineNotOrdered line in @event.Lines)
        {
            decimal left = line.Quantity;
            foreach (MaterialRequestLine row in rows.Where(r => r.ItemId == line.ProductId).OrderBy(r => order[r.RequestId]))
            {
                if (left <= 0)
                {
                    break;
                }

                decimal take = row.MarkPurchaseNotOrdered(left, line.Reason);
                if (take > 0)
                {
                    left -= take;
                    touched.Add(row.RequestId);
                }
            }
        }

        foreach (MaterialRequest request in requests.Where(r => touched.Contains(r.Id)))
        {
            List<MaterialRequestLine> own = [.. rows.Where(r => r.RequestId == request.Id)];
            bool transferDone = request.TransferDocumentId is not { } transfer
                || (await stock.GetDocumentsAsync([transfer], ct)).FirstOrDefault()?.Status is "Submitted" or "Cancelled";
            if (!transferDone || own.Any(r => r.PurchaseOpenQty > 0))
            {
                continue;
            }

            bool any = own.Any(r => r.ReceivedQty > 0 || r.PurchaseReceivedQty > 0);
            if (!any && request.TransferDocumentId is null && request.Status == MaterialRequestStatus.Submitted)
            {
                string reason = own.Select(r => r.PurchaseNotOrderedReason).FirstOrDefault(r => r != null) ?? KitchenPurchaseNotOrderedReasons.ItemInactive;
                request.Reject(KitchenLabels.NotOrdered(reason)).ThrowIfFailed();
                continue;
            }

            request.SetFulfilment(complete: true, any: any);
        }

        await PurchaseCutShort.MarkAsync(
            db, [.. requests.Where(r => touched.Contains(r.Id) && r.LineId is not null).Select(r => r.LineId!.Value)], time.GetUtcNow().UtcDateTime, ct);

        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, ct);
    }
}
