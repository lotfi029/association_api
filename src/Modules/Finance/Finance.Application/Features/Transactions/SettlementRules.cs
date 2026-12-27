using Finance.Contracts;
using Finance.Domain.Categories;
using Finance.Domain.Entries;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

/// <summary>What a settling document takes from the entry it settles: the forced category and the party.</summary>
internal sealed record SettlementTarget(Guid EntryId, Guid FundId, Guid CategoryId, Guid? PartySupplierId, string? PartyText);

/// <summary>
/// Rev. 2 §3.4 "Settlement": an Expense with <c>SettlesEntryId</c> pays what we owe, an Income collects what is owed to us.
/// The entry must be Approved and of that side (an expense ↔ a WeOwe entry, an income ↔ an OwedToUs entry); the document stands on
/// its fund (409 <c>Entry.SettlementInvalid</c>); the amount must not exceed its open amount less the other live
/// settlements (Draft or PendingApproval, 409 <c>Entry.OverSettled</c>). The category is forced to «سداد مستحقات» /
/// «تحصيل مستحقات» and the party to the entry's. Checked at create, submit and (under the entry lock) at approval.
/// </summary>
internal static class SettlementRules
{
    /// <summary>The entry a new Draft settles, or null when it settles none. The document's fund is the entry's.</summary>
    public static async Task<Result<SettlementTarget?>> ForDraftAsync(
        FinanceDbContext db, IFundContext fundContext, TransactionType type, Guid? entryId, decimal amount, CancellationToken ct)
    {
        if (entryId is not Guid id)
        {
            return Result.Success<SettlementTarget?>(null);
        }

        Result<SettlementTarget> target = await CheckAsync(db, fundContext, type, id, null, amount, null, ct);
        return target.IsFailure ? Result.Failure<SettlementTarget?>(target.Error) : Result.Success<SettlementTarget?>(target.Value);
    }

    public static async Task<Result<SettlementTarget>> CheckAsync(
        FinanceDbContext db, IFundContext fundContext, TransactionType type, Guid entryId, Guid? fundId, decimal amount, Guid? excludeDocId, CancellationToken ct)
    {
        SimpleEntry? entry = await db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(e => e.Id == entryId, ct);
        if (entry is null)
        {
            return Result.Failure<SettlementTarget>(EntryErrors.NotFound);
        }

        bool sideOk = type == TransactionType.Expense ? entry.FromPlace == EntryPlace.WeOwe : entry.ToPlace == EntryPlace.OwedToUs;
        if (entry.Status != EntryStatus.Approved || entry.OpenAmount is null || !sideOk || fundId is Guid f && f != entry.FundId)
        {
            return Result.Failure<SettlementTarget>(EntryErrors.SettlementInvalid);
        }

        decimal pending = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.SettlesEntryId == entryId && t.Id != excludeDocId && t.ReversesTransactionId == null
                && (t.Status == TransactionStatus.Draft || t.Status == TransactionStatus.PendingApproval))
            .SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;
        if (amount > entry.OpenAmount - pending)
        {
            return Result.Failure<SettlementTarget>(EntryErrors.OverSettled);
        }

        string code = type == TransactionType.Expense ? TransactionCategory.SystemCodes.SettlePay : TransactionCategory.SystemCodes.SettleCollect;
        Guid categoryId = await db.TransactionCategories.Where(c => c.Code == code).Select(c => c.Id).FirstAsync(ct);
        return Result.Success(new SettlementTarget(entry.Id, entry.FundId, categoryId, entry.PartySupplierId, entry.PartyText));
    }
}
