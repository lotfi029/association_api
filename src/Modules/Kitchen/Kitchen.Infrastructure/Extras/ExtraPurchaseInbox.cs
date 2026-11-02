using System.Globalization;
using BuildingBlocks.Persistence;
using Inventory.Contracts;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Extras;

/// <summary>
/// KX (plan §3.5, C3, C5, C7, R1, R3): what the kitchen does when an EXTRA's purchase order is received or cancelled - the
/// branch the two PO inbox handlers run FIRST. Both are system-authored, never throw for a business reason (the outbox would
/// retry forever), and run after the handler took <c>KitchenReadinessLock</c>; the extra row is then locked
/// (<see cref="ExtraLock"/>, R1).
/// <list type="bullet">
/// <item><b>Received in full</b>: an Extra-purpose request for what arrived (capped at the extra's purchase part minus what
/// the purchase side already holds - KXF-1/F1), Submitted,
/// <c>SourcePurchaseOrderId</c> = the PO, linked to the order. <b>Idempotent (C3)</b>: an existing request for
/// (extra, PO) - any status - makes a replay a no-op, and <c>UX_MaterialRequests_SourceExtra_Live</c> backs it.</item>
/// <item><b>Closed short (R3)</b>: the missing quantity comes off the extra (<c>Quantity</c>, <c>ToPurchaseQty</c> = what was
/// received) and off its order line (planned down, actual = min) - deleted when nothing is left (C9); a same-status history
/// row keeps the old and new values. A purchase that delivered nothing to an extra with nothing else cancels the extra.</item>
/// <item><b>The order is no longer open, or the extra was cancelled (C7)</b>: no request - the goods stay in the store;
/// <c>SourceStatus = ReceivedAfterClose</c> («مستلم بعد الإغلاق» in the report).</item>
/// <item><b>Cancelled (C5)</b>: the extra's PO is cleared and <c>SourceStatus = PurchaseCancelled</c> - the extra is NOT
/// cancelled; the kitchen cancels or reduces it (the dashboard lists it).</item>
/// </list>
/// <para><b>AMS0002-exempt, per-method</b> (Kitchen's non-handler-helper list): system-authored inbox reactions.</para>
/// </summary>
internal static class ExtraPurchaseInbox
{
#pragma warning disable AMS0002 // system-authored reaction to an Inventory event - see class doc comment
    public static async Task ReceivedAsync(
        KitchenDbContext db, IPurchaseOrderDirectory purchaseOrders, Guid extraId, Guid purchaseOrderId, bool closedShort, DateOnly today, CancellationToken ct)
    {
        ProductionExtra? extra = await ExtraLock.LockAsync(db, extraId, ct);
        if (extra is null || extra.PurchaseOrderId != purchaseOrderId)
        {
            return;
        }

        ProductionOrder order = await db.ProductionOrders.FirstAsync(o => o.Id == extra.ProductionOrderId, ct);
        decimal received = (await purchaseOrders.GetLinesAsync(purchaseOrderId, ct))
            .Where(l => l.ProductId == extra.ProductId).Sum(l => l.ReceivedQuantity);

        if (extra.Status != ExtraStatus.Approved || !order.IsOpen)
        {
            if (extra.SourceStatus != ExtraSourceStatus.ReceivedAfterClose)
            {
                extra.MarkReceivedAfterClose(string.Create(CultureInfo.InvariantCulture,
                    $"استُلم أمر الشراء ({received:0.###}) بعد إغلاق أمر الإنتاج أو المادة الإضافية؛ البضاعة باقية في المخزن"));
            }

            return;
        }

        if (closedShort && extra.SourceStatus != ExtraSourceStatus.ClosedShort && received < extra.ToPurchaseQty)
        {
            decimal missing = extra.ToPurchaseQty - received;
            decimal oldQuantity = extra.Quantity;
            decimal oldPurchase = extra.ToPurchaseQty;
            decimal planned = await db.ProductionOrderLines.Where(l => l.Id == extra.ProductionOrderLineId).Select(l => l.PlannedQty).FirstOrDefaultAsync(ct);
            await ExtraDocuments.RemoveOrShrinkLineAsync(db, extra, planned - missing, "أُغلق أمر الشراء ناقصًا", ct);
            if (oldQuantity - missing <= 0)
            {
                extra.Cancel("أُغلق أمر الشراء دون استلام شيء؛ أُلغيت المادة الإضافية", bySystem: true);
                order.MarkLinesChanged();
                return;
            }

            extra.MarkClosedShort(missing, received, string.Create(CultureInfo.InvariantCulture,
                $"أُغلق أمر الشراء ناقصًا: الكمية {oldQuantity:0.###} ← {oldQuantity - missing:0.###}، الشراء {oldPurchase:0.###} ← {received:0.###}")).ThrowIfFailed();
            order.MarkLinesChanged();
        }

        // KXF-1 (F1): sized from what the purchase side still lacks - a reduce before the receipt lowered ToPurchaseQty,
        // and anything the purchase side already holds (issued on any request + the live open remainder) is not asked
        // twice. A replay finds the (extra, PO) request it already raised (C3) and does nothing.
        if (await db.MaterialRequests.AnyAsync(r => r.SourceExtraId == extra.Id && r.SourcePurchaseOrderId == purchaseOrderId, ct))
        {
            return;
        }

        ExtraRequests.Outstanding outstanding = await ExtraRequests.OutstandingAsync(db, extra.Id, ct);
        decimal toRequest = Math.Min(received, extra.ToPurchaseQty - outstanding.Purchase.Committed);
        if (toRequest <= 0)
        {
            return;
        }

        string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
        DateOnly neededBy = order.ProductionDate
            ?? await db.ProductionPlans.Where(p => p.Id == extra.PlanId).Select(p => (DateOnly?)p.PlanDate).FirstOrDefaultAsync(ct)
            ?? today;
        MaterialRequest request = MaterialRequest.CreateForExtra(number, order.KitchenId, neededBy, extra.PlanId, extra.Id, purchaseOrderId).ValueOrThrow();
        request.Submit();
        db.MaterialRequests.Add(request);
        db.MaterialRequestLines.Add(MaterialRequestLine.CreateForExtra(request.Id, extra.ProductId, toRequest, extra.Id).ValueOrThrow());
        db.ProductionOrderRequests.Add(ProductionOrderRequest.Create(order.Id, request.Id).ValueOrThrow());
        extra.Note(string.Create(CultureInfo.InvariantCulture, $"استُلم أمر الشراء؛ طُلب {toRequest:0.###} من المخزن ({number})"), bySystem: true);
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // system-authored reaction to an Inventory event - see class doc comment
    public static async Task CancelledAsync(KitchenDbContext db, Guid extraId, Guid purchaseOrderId, CancellationToken ct)
    {
        ProductionExtra? extra = await ExtraLock.LockAsync(db, extraId, ct);
        if (extra is null || extra.PurchaseOrderId != purchaseOrderId)
        {
            return;
        }

        extra.MarkPurchaseCancelled("أمر الشراء أُلغي؛ ألغِ المادة الإضافية أو خفّضها");
    }
#pragma warning restore AMS0002
}
