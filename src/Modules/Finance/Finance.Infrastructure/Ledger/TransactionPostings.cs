using Finance.Domain.Enums;
using Finance.Domain.Transactions;

namespace Finance.Infrastructure.Ledger;

/// <summary>
/// The one place a money document turns into signed account movements (plan §2): income +, expense −, transfer − on the
/// source and + on the destination, a fund transfer the same on one account, adjustment by its sign, and a reversal the exact opposite of its original (D-FIN-13),
/// dated and numbered as the reversal itself. Each posting names the document's fund: the destination of a transfer its
/// <c>ToFundId</c>, a reversal the funds of its original's postings. Used by the approval (the postings), by the submit
/// reservation (the pending outflows of an account) and by the reports - never re-derived elsewhere.
/// </summary>
internal static class TransactionPostings
{
    /// <summary>The postings of <paramref name="t"/>; <paramref name="original"/> is required for a reversal.</summary>
    public static IReadOnlyList<Posting> For(FinancialTransaction t, FinancialTransaction? original)
    {
        if (t.Type == TransactionType.Reversal)
        {
            if (original is null || original.Id != t.ReversesTransactionId)
            {
                throw new ArgumentException("A reversal needs its original.", nameof(original));
            }

            (LedgerEntryType @in, LedgerEntryType @out) = original.Type == TransactionType.FundTransfer
                ? (LedgerEntryType.FundIn, LedgerEntryType.FundOut)
                : (LedgerEntryType.ReversalIn, LedgerEntryType.ReversalOut);
            return [.. For(original, null).Select(p => new Posting(
                p.AccountId, p.FundId, -p.Amount, p.Amount > 0 ? @out : @in, t.Id, t.Date, t.CategoryId))];
        }

        Posting P(Guid? accountId, Guid? fundId, decimal amount, LedgerEntryType type) => new(
            accountId ?? throw new InvalidOperationException($"{t.Number} has no account to post to."),
            fundId ?? throw new InvalidOperationException($"{t.Number} has no fund to post to."),
            amount, type, t.Id, t.Date, t.CategoryId);

        return t.Type switch
        {
            TransactionType.Income => [P(t.AccountId, t.FundId, t.Amount, LedgerEntryType.Income)],
            TransactionType.Expense => [P(t.AccountId, t.FundId, -t.Amount, LedgerEntryType.Expense)],
            TransactionType.Transfer =>
            [
                P(t.FromAccountId, t.FundId, -t.Amount, LedgerEntryType.TransferOut),
                P(t.ToAccountId, t.ToFundId, t.Amount, LedgerEntryType.TransferIn),
            ],
            TransactionType.FundTransfer =>
            [
                P(t.AccountId, t.FundId, -t.Amount, LedgerEntryType.FundOut),
                P(t.AccountId, t.ToFundId, t.Amount, LedgerEntryType.FundIn),
            ],
            TransactionType.Adjustment => t.AdjustmentSign == 1
                ? [P(t.AccountId, t.FundId, t.Amount, LedgerEntryType.AdjustmentIn)]
                : [P(t.AccountId, t.FundId, -t.Amount, LedgerEntryType.AdjustmentOut)],
            _ => throw new InvalidOperationException($"Unknown transaction type {t.Type}."),
        };
    }

    /// <summary>FRD-A3: whether <see cref="For"/> can build <paramref name="t"/>'s postings yet - every account it posts to is
    /// set (a system Draft may still wait for its account) and a reversal has its original.</summary>
    public static bool HasAccounts(FinancialTransaction t, FinancialTransaction? original) => t.Type switch
    {
        TransactionType.Reversal => original is not null && original.Id == t.ReversesTransactionId && HasAccounts(original, null),
        TransactionType.Income or TransactionType.Expense or TransactionType.Adjustment or TransactionType.FundTransfer => t.AccountId is not null,
        TransactionType.Transfer => t.FromAccountId is not null && t.ToAccountId is not null,
        _ => false,
    };

    /// <summary><see cref="For"/>'s rule by fund, for a sum over many documents: which way a document of this type moves its
    /// <c>FundId</c> and its <c>ToFundId</c> (+1 in, -1 out, 0 not at all). A reversal is the opposite of its original's type.</summary>
    public static (int Fund, int ToFund) FundSigns(TransactionType type, short? adjustmentSign) => type switch
    {
        TransactionType.Income => (1, 0),
        TransactionType.Expense => (-1, 0),
        TransactionType.Transfer or TransactionType.FundTransfer => (-1, 1),
        TransactionType.Adjustment => (adjustmentSign == 1 ? 1 : -1, 0),
        _ => throw new InvalidOperationException($"Unknown transaction type {type}."),
    };

    /// <summary>How much <paramref name="t"/> takes out of <paramref name="accountId"/> when approved (0 when it only puts
    /// money in, does not touch it, or moves it from one fund to another inside it).</summary>
    public static decimal OutflowFrom(FinancialTransaction t, FinancialTransaction? original, Guid accountId) =>
        -Math.Min(0m, For(t, original).Where(p => p.AccountId == accountId).Sum(p => p.Amount));
}
