namespace Finance.Contracts.Funds;

/// <summary>KD-6 / D14: what production may read about a fund - its balance (the sum of its own movements), its expenses still
/// waiting (Draft / PendingApproval), what it spent in a date range (approved expenses net of approved reversals), and the
/// expenses made from given purchase receipts or production other costs. Org-wide by design: one fund's totals and document
/// numbers; production gates it with Costing.View. No kitchen or season (D14).</summary>
public interface IKitchenFundReader
{
    /// <summary>The snapshot of <paramref name="fundId"/>; the spent figures cover [<paramref name="spentFrom"/>,
    /// <paramref name="spentTo"/>]. Null when the fund doesn't exist.</summary>
    Task<KitchenFundSnapshot?> GetFundAsync(Guid fundId, DateOnly spentFrom, DateOnly spentTo, CancellationToken ct = default);

    /// <summary>KH (B2): a fund's approved spending per day in [<paramref name="from"/>, <paramref name="to"/>], net of approved
    /// reversals (a reversal counts negative on its own date, under its original's kind). Kind: <c>Materials</c> (a purchase
    /// receipt's expense, or the kitchen / store purchase category), <c>OtherCost</c> (a production «تكلفة أخرى»,
    /// <see cref="KitchenSpendDay.SourceKitchenCostId"/> names it), <c>Other</c> (anything else).</summary>
    Task<IReadOnlyList<KitchenSpendDay>> GetSpendAsync(Guid fundId, DateOnly from, DateOnly to, CancellationToken ct = default);

    Task<IReadOnlyList<KitchenExpenseRef>> GetByReceiptsAsync(IReadOnlyCollection<Guid> receiptIds, CancellationToken ct = default);

    /// <summary>KOC: the expenses of the kitchen's «تكاليف أخرى», by the ids the kitchen assigned. An id with no row yet
    /// (the outbox hasn't delivered the cost) is simply missing from the answer.</summary>
    Task<IReadOnlyList<KitchenCostExpenseRef>> GetCostExpensesAsync(IReadOnlyCollection<Guid> expenseIds, CancellationToken ct = default);
}

/// <summary>KOC: a kitchen cost's expense. Status is the Finance status name; <see cref="Reversed"/> = an approved reversal
/// exists (so the money came back).</summary>
public sealed record KitchenCostExpenseRef(
    Guid Id, string Number, string Status, decimal Amount, bool NeedsReview, bool Reversed, DateTime? ApprovedAtUtc);

/// <summary>KH: one (day, kind, kitchen cost) sum of the kitchen's spending.</summary>
public sealed record KitchenSpendDay(DateOnly Date, string Kind, Guid? SourceKitchenCostId, decimal Amount);

/// <summary><c>AccountCount</c>: the active accounts that belong to the fund. <c>Balance</c>: the sum of the fund's own
/// movements, whatever account they are on.</summary>
public sealed record KitchenFundSnapshot(
    Guid FundId, string FundNameAr, bool IsActive, int AccountCount, decimal Balance,
    decimal PendingExpenses, int PendingCount, int NeedsReviewCount, decimal Spent, int SpentCount);

/// <summary>An expense made from a purchase receipt (<see cref="SourceReceiptId"/>). Status is the
/// Finance status name (Draft, PendingApproval, Approved, Rejected, Cancelled); <see cref="Reversed"/> = an approved reversal exists.</summary>
public sealed record KitchenExpenseRef(
    Guid Id, string Number, Guid SourceReceiptId, string Status, decimal Amount, bool NeedsReview, bool Reversed,
    DateTime CreatedAtUtc, DateTime? ApprovedAtUtc);
