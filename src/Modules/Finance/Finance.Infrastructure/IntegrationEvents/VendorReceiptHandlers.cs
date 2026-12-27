using System.Globalization;
using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Finance.Contracts.Events;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Funds;
using Finance.Domain.Transactions;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.IntegrationEvents;

/// <summary>
/// F6 (D-FIN-20, O5, R9): a vendor receipt was confirmed in Inventory - record a Draft expense for it, on the receiving
/// warehouse's fund (KPW; else the General fund). A purchase of the kitchen goes under «مشتريات المطبخ», any other under
/// «مشتريات المخزن», whatever the fund (both fit any fund). PNK D14: no kitchen or season dimension (the event's <c>KitchenId</c> is always null now). No account is picked - the
/// accountant chooses it before submitting. The amount is the valued total (0 «بلا سعر» when no line is valued; submit
/// refuses it until an amount is set).
/// <para>
/// «المصدر» and the category (kitchen or store) are one answer, asked of Inventory (<see cref="IPurchaseOrderDirectory.IsForKitchenAsync"/>) by the purchase
/// order and the warehouse, which the event has always carried, and never read from the fund. So an event already in the outbox
/// needs no new property and gets the same answer as a new one. A <c>KitchenId</c>, which only an event from before PNK can
/// carry, also means the kitchen.
/// </para>
/// <para>
/// <b>Never throws for a business reason</b> (the outbox retries a thrown handler forever, K0): a missing or inactive
/// category, an inactive fund, or unvalued lines still record the draft, with
/// <c>NeedsReview</c> and the reasons. <b>Idempotent twice over</b>: the inbox dedupes the event id, and a draft already
/// carrying this <c>SourceReceiptId</c> makes a replay (a reset outbox row with the inbox row deleted) a no-op; the partial
/// unique index <c>UX_FinancialTransactions_SourceReceiptId</c> is the backstop. Stages and saves inside
/// <c>InboxDedupeDecorator</c>'s transaction, which also dispatches the status-history domain event.
/// </para>
/// <para><b>AMS0002-exempt, per-method</b>: a system-authored reaction to an Inventory event - there is no caller to scope
/// by (the Kitchen <c>PurchaseOrderReceivedHandler</c> precedent). Listed in CLAUDE.md.</para>
/// </summary>
internal sealed class VendorReceiptConfirmedHandler(FinanceDbContext db, IPurchaseOrderDirectory purchaseOrders) : IIntegrationEventHandler<VendorReceiptConfirmed>
{
#pragma warning disable AMS0002 // system-authored reaction to an Inventory event - see class doc comment
    public async Task HandleAsync(VendorReceiptConfirmed @event, CancellationToken ct)
    {
        if (await db.FinancialTransactions.AnyAsync(t => t.SourceReceiptId == @event.ReceiptId, ct))
        {
            return;
        }

        // KPW: the receiving warehouse's own fund when it names one; otherwise the system General fund.
        Fund? fund = @event.FundId is Guid fundId ? await db.Funds.FirstOrDefaultAsync(f => f.Id == fundId, ct) : null;
        fund ??= await db.Funds.Where(f => f.IsSystem && f.Kind == FundKind.General).OrderBy(f => f.CreatedAtUtc).FirstOrDefaultAsync(ct);
        if (fund is null)
        {
            // Both system funds are seeded on every boot (FinanceSeeder); nothing to record against without one.
            return;
        }

        List<string> reasons = [];
        if (!fund.IsActive)
        {
            reasons.Add(FinancialTransaction.FundInactiveReason);
        }

        bool forKitchen = @event.KitchenId is not null || await purchaseOrders.IsForKitchenAsync(@event.PurchaseOrderId, @event.WarehouseId, ct);
        string code = forKitchen ? TransactionCategory.SystemCodes.KitchenPurchases : TransactionCategory.SystemCodes.StorePurchases;
        TransactionCategory? category = await db.TransactionCategories.FirstOrDefaultAsync(c => c.Code == code, ct);
        if (category is null || !category.IsActive)
        {
            reasons.Add("تصنيف المشتريات غير موجود أو غير نشط");
        }

        if (@event.UnvaluedLineCount > 0)
        {
            reasons.Add(@event.ValuedLineCount == 0
                ? "بلا سعر - لا يوجد بند مسعَّر في إيصال الاستلام"
                : $"بنود بلا سعر في إيصال الاستلام: {@event.UnvaluedLineCount}");
        }

        if (@event.ValuedTotal > FinancialTransaction.MaxAmount)
        {
            // Capped (the CHECK's limit) and flagged, never dropped - the document still needs a person.
            reasons.Add($"قيمة الإيصال {@event.ValuedTotal.ToString("0.00", CultureInfo.InvariantCulture)} تتجاوز الحد الأقصى للحركة");
        }

        string number = await DocumentNumbering.NextAsync(db, "exp", "EXP", ct);
        decimal amount = Math.Clamp(@event.ValuedTotal, 0m, FinancialTransaction.MaxAmount);
        db.FinancialTransactions.Add(FinancialTransaction.NewSystemExpenseDraft(
            number, @event.ReceiptDate, amount, fund.Id, fund.Kind, category?.IsActive == true ? category.Id : null, @event.SupplierId,
            @event.ReceiptId, @event.PurchaseOrderId, forKitchen,
            @event.ReceiptNumber, $"إيصال استلام {@event.ReceiptNumber}", reasons.Count == 0 ? null : string.Join("؛ ", reasons)).ValueOrThrow());
        await db.SaveChangesAsync(ct);
    }
#pragma warning restore AMS0002
}

/// <summary>
/// F6 (D-FIN-20, N5): a vendor receipt was cancelled in Inventory. Its draft (Draft or PendingApproval) is cancelled by the
/// system with the history reason «أُلغي إيصال الاستلام»; an Approved one is left as it is (money already moved - a person
/// reverses it if needed) and flagged <c>NeedsReview</c>, the reason appended to any earlier one (FIN-FIX-1 C4); a Rejected/Cancelled one, or none at all (a receipt confirmed
/// before F6 - no backfill, R8), needs nothing. Takes the document's <c>FOR UPDATE</c> first (R2), so it can't interleave
/// with an approval of the same draft. Never throws for a business reason; idempotent (a replay finds it already Cancelled).
/// <para><b>AMS0002-exempt, per-method</b>: same reasoning as <see cref="VendorReceiptConfirmedHandler"/>.</para>
/// </summary>
internal sealed class VendorReceiptCancelledHandler(FinanceDbContext db, TimeProvider timeProvider) : IIntegrationEventHandler<VendorReceiptCancelled>
{
    public const string CancelReason = "أُلغي إيصال الاستلام";

#pragma warning disable AMS0002 // system-authored reaction to an Inventory event - see class doc comment
    public async Task HandleAsync(VendorReceiptCancelled @event, CancellationToken ct)
    {
        await db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"FinancialTransactions\" WHERE \"SourceReceiptId\" = {@event.ReceiptId} FOR UPDATE")
            .ToListAsync(ct);
        FinancialTransaction? draft = await db.FinancialTransactions.FirstOrDefaultAsync(t => t.SourceReceiptId == @event.ReceiptId, ct);
        if (draft is null)
        {
            return;
        }

        switch (draft.Status)
        {
            case TransactionStatus.Draft or TransactionStatus.PendingApproval:
                draft.Cancel(null, timeProvider.GetUtcNow().UtcDateTime, CancelReason).ThrowIfFailed();
                break;
            // FIN-FIX-1 (C4): appended to an earlier reason («بنود بلا سعر…»), never overwriting it; already there → no-op.
            case TransactionStatus.Approved when !draft.NeedsReview || draft.NeedsReviewReason?.Contains(ApprovedReason, StringComparison.Ordinal) != true:
                draft.FlagNeedsReview(ApprovedReason).ThrowIfFailed();
                break;
            default:
                return;
        }

        await db.SaveChangesAsync(ct);
    }
#pragma warning restore AMS0002

    private const string ApprovedReason = "أُلغي إيصال الاستلام بعد ترحيل الصرف - راجِع وعكِس إن لزم";
}
