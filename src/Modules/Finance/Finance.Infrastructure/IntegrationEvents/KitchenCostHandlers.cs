using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Finance.Contracts.Events;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Funds;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.IntegrationEvents;

/// <summary>
/// KOC: a production line got a «تكلفة أخرى» - record a system Draft expense on the line's fund (else the Kitchen fund) under
/// «تكاليف تشغيل المطبخ», with the id the kitchen assigned. No account - the finance manager picks it and submits.
/// <para>
/// <b>Never throws for a business reason</b> (K0): an inactive fund or a missing category still records the draft, flagged <c>NeedsReview</c>. <b>Idempotent</b>: the inbox dedupes the event id, and an
/// existing row with the assigned id makes a replay a no-op (the primary key is the backstop).
/// </para>
/// <para><b>AMS0002-exempt, per-method</b>: a system-authored reaction to a Kitchen event (the vendor-receipt precedent).
/// Listed in CLAUDE.md.</para>
/// </summary>
internal sealed class KitchenOtherCostRecordedHandler(FinanceDbContext db) : IIntegrationEventHandler<KitchenOtherCostRecorded>
{
#pragma warning disable AMS0002 // system-authored reaction to a Kitchen event - see class doc comment
    public async Task HandleAsync(KitchenOtherCostRecorded @event, CancellationToken ct)
    {
        if (await db.FinancialTransactions.AnyAsync(t => t.Id == @event.ExpenseId, ct))
        {
            return;
        }

        // PNK D14: the production line names its own fund; the system Kitchen fund only when it doesn't (an older event).
        Fund? fund = @event.FundId is { } fundId ? await db.Funds.FirstOrDefaultAsync(f => f.Id == fundId, ct) : null;
        fund ??= await db.Funds.Where(f => f.IsSystem && f.Kind == FundKind.Kitchen).OrderBy(f => f.CreatedAtUtc).FirstOrDefaultAsync(ct);
        if (fund is null)
        {
            return;
        }

        List<string> reasons = [];
        if (!fund.IsActive)
        {
            reasons.Add(FinancialTransaction.FundInactiveReason);
        }

        TransactionCategory? category = await db.TransactionCategories
            .FirstOrDefaultAsync(c => c.Code == TransactionCategory.SystemCodes.KitchenOperating, ct);
        if (category is null || !category.IsActive)
        {
            reasons.Add("تصنيف «تكاليف تشغيل المطبخ» غير موجود أو غير نشط");
        }

        string number = await DocumentNumbering.NextAsync(db, "exp", "EXP", ct);
        decimal amount = Math.Clamp(@event.Amount, 0.01m, FinancialTransaction.MaxAmount);
        db.FinancialTransactions.Add(FinancialTransaction.NewKitchenCostDraft(
            @event.ExpenseId, number, @event.Date, amount, fund.Id, fund.Kind, category?.IsActive == true ? category.Id : null,
            @event.CostId, @event.CostNameAr, @event.RequestNumber,
            KitchenCostText.Notes(@event.RequestNumber, @event.CostNameAr, @event.Notes),
            reasons.Count == 0 ? null : string.Join("؛ ", reasons)).ValueOrThrow());
        await db.SaveChangesAsync(ct);
    }
#pragma warning restore AMS0002
}

/// <summary>KOC: the kitchen changed a cost. A Draft expense follows it (amount, payee text, notes); any other state is
/// flagged <c>NeedsReview</c> (the kitchen refuses an edit once the expense left Draft, so this only covers a race).
/// Locks the document first (R2). <b>AMS0002-exempt, per-method</b>: same as <see cref="KitchenOtherCostRecordedHandler"/>.</summary>
internal sealed class KitchenOtherCostChangedHandler(FinanceDbContext db) : IIntegrationEventHandler<KitchenOtherCostChanged>
{
#pragma warning disable AMS0002 // system-authored reaction to a Kitchen event - see KitchenOtherCostRecordedHandler
    public async Task HandleAsync(KitchenOtherCostChanged @event, CancellationToken ct)
    {
        await KitchenCostText.LockAsync(db, @event.ExpenseId, ct);
        FinancialTransaction? doc = await db.FinancialTransactions.FirstOrDefaultAsync(t => t.Id == @event.ExpenseId, ct);
        if (doc is null)
        {
            return;
        }

        // INT-2: the line moved to another fund - a Draft follows it, anything later is flagged for a person.
        Fund? newFund = @event.FundId is Guid fundId && fundId != doc.FundId
            ? await db.Funds.FirstOrDefaultAsync(f => f.Id == fundId, ct)
            : null;
        if (doc.Status == TransactionStatus.Draft)
        {
            doc.UpdateKitchenCostDraft(
                Math.Clamp(@event.Amount, 0.01m, FinancialTransaction.MaxAmount), @event.CostNameAr, @event.RequestNumber,
                KitchenCostText.Notes(@event.RequestNumber, @event.CostNameAr, @event.Notes)).ThrowIfFailed();
            if (newFund is not null)
            {
                doc.MoveKitchenCostDraftToFund(newFund.Id, newFund.Kind).ThrowIfFailed();
            }
        }
        else if (newFund is not null)
        {
            if (doc.NeedsReviewReason?.Contains(FundMoved, StringComparison.Ordinal) != true)
            {
                doc.FlagNeedsReview(FundMovedReason).ThrowIfFailed();
            }
        }
        else
        {
            doc.FlagNeedsReview("عُدّلت التكلفة في المطبخ بعد إرسال مستند الصرف - راجِع المبلغ").ThrowIfFailed();
        }

        await db.SaveChangesAsync(ct);
    }
#pragma warning restore AMS0002

    /// <summary>The part of <see cref="FundMovedReason"/> that never changed: a document flagged before its wording did is
    /// still recognised, so it is not flagged twice.</summary>
    private const string FundMoved = "نُقل بند الإنتاج إلى صندوق آخر";
    private const string FundMovedReason = FundMoved + " بعد إرسال مستند الصرف - راجِع الصندوق";
}

/// <summary>KOC: the kitchen removed a cost (or deleted its request). A Draft or Pending expense is cancelled by the system
/// with the history reason <see cref="CancelReason"/>; an Approved one is flagged <c>NeedsReview</c> (money moved - a person
/// reverses it); a Rejected or Cancelled one, or none, needs nothing. Idempotent. <b>AMS0002-exempt, per-method</b>.</summary>
internal sealed class KitchenOtherCostRemovedHandler(FinanceDbContext db, TimeProvider timeProvider) : IIntegrationEventHandler<KitchenOtherCostRemoved>
{
    public const string CancelReason = "أُزيلت التكلفة من بند الإنتاج";
    private const string ApprovedReason = "أُزيلت التكلفة من بند الإنتاج بعد ترحيل الصرف - راجِع وعكِس إن لزم";

#pragma warning disable AMS0002 // system-authored reaction to a Kitchen event - see KitchenOtherCostRecordedHandler
    public async Task HandleAsync(KitchenOtherCostRemoved @event, CancellationToken ct)
    {
        await KitchenCostText.LockAsync(db, @event.ExpenseId, ct);
        FinancialTransaction? doc = await db.FinancialTransactions.FirstOrDefaultAsync(t => t.Id == @event.ExpenseId, ct);
        if (doc is null)
        {
            return;
        }

        switch (doc.Status)
        {
            case TransactionStatus.Draft or TransactionStatus.PendingApproval:
                doc.Cancel(null, timeProvider.GetUtcNow().UtcDateTime, CancelReason).ThrowIfFailed();
                break;
            case TransactionStatus.Approved when doc.ReversedByTransactionId is null
                && doc.NeedsReviewReason?.Contains(ApprovedReason, StringComparison.Ordinal) != true:
                doc.FlagNeedsReview(ApprovedReason).ThrowIfFailed();
                break;
            default:
                return;
        }

        await db.SaveChangesAsync(ct);
    }
#pragma warning restore AMS0002
}

internal static class KitchenCostText
{
    public static string Notes(string requestNumber, string name, string? note) =>
        string.IsNullOrWhiteSpace(note) ? $"تكلفة أخرى «{name}» - بند الإنتاج {requestNumber}" : $"تكلفة أخرى «{name}» - بند الإنتاج {requestNumber}: {note}";

    public static Task LockAsync(FinanceDbContext db, Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"FinancialTransactions\" WHERE \"Id\" = {id} FOR UPDATE").ToListAsync(ct);
}
