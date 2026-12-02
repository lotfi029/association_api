namespace Finance.Contracts.Funds;

/// <summary>KD-6: what the kitchen may read about its own fund (the one active fund of kind Kitchen) - the balance of its
/// active accounts, the kitchen expenses still waiting (Draft / PendingApproval), what was spent in a season (approved
/// expenses net of approved reversals), and the expenses made from given purchase receipts (the request timeline).
/// Org-wide by design: the Kitchen fund only, totals and document numbers; the kitchen gates it with Costing.View.</summary>
public interface IKitchenFundReader
{
    Task<KitchenFundSnapshot?> GetAsync(Guid? kitchenId, Guid? seasonId, CancellationToken ct = default);

    Task<IReadOnlyList<KitchenExpenseRef>> GetByReceiptsAsync(IReadOnlyCollection<Guid> receiptIds, CancellationToken ct = default);

    /// <summary>KOC: the expenses of the kitchen's «تكاليف أخرى», by the ids the kitchen assigned. An id with no row yet
    /// (the outbox hasn't delivered the cost) is simply missing from the answer.</summary>
    Task<IReadOnlyList<KitchenCostExpenseRef>> GetCostExpensesAsync(IReadOnlyCollection<Guid> expenseIds, CancellationToken ct = default);
}

/// <summary>KOC: a kitchen cost's expense. Status is the Finance status name; <see cref="Reversed"/> = an approved reversal
/// exists (so the money came back).</summary>
public sealed record KitchenCostExpenseRef(
    Guid Id, string Number, string Status, decimal Amount, bool NeedsReview, bool Reversed, DateTime? ApprovedAtUtc);

public sealed record KitchenFundSnapshot(
    Guid FundId, string FundNameAr, bool IsActive, int AccountCount, decimal Balance,
    decimal PendingExpenses, int PendingCount, int NeedsReviewCount, decimal SpentInSeason, int SpentCount);

/// <summary>An expense of the Kitchen fund made from a purchase receipt (<see cref="SourceReceiptId"/>). Status is the
/// Finance status name (Draft, PendingApproval, Approved, Rejected, Cancelled); <see cref="Reversed"/> = an approved reversal exists.</summary>
public sealed record KitchenExpenseRef(
    Guid Id, string Number, Guid SourceReceiptId, string Status, decimal Amount, bool NeedsReview, bool Reversed,
    DateTime CreatedAtUtc, DateTime? ApprovedAtUtc);
