namespace Finance.Contracts.Funds;

/// <summary>KD-6 / D14: what production may read of Finance - the expenses made from given purchase receipts or production other
/// costs. Org-wide by design: amounts and document numbers; production gates it with Costing.View. The fund's balance is
/// <see cref="IFundCheckReader"/>'s.</summary>
public interface IKitchenFundReader
{
    Task<IReadOnlyList<KitchenExpenseRef>> GetByReceiptsAsync(IReadOnlyCollection<Guid> receiptIds, CancellationToken ct = default);

    /// <summary>KOC: the expenses of the kitchen's «تكاليف أخرى», by the ids the kitchen assigned. An id with no row yet
    /// (the outbox hasn't delivered the cost) is simply missing from the answer.</summary>
    Task<IReadOnlyList<KitchenCostExpenseRef>> GetCostExpensesAsync(IReadOnlyCollection<Guid> expenseIds, CancellationToken ct = default);
}

/// <summary>KOC: a kitchen cost's expense. Status is the Finance status name; <see cref="Reversed"/> = an approved reversal
/// exists (so the money came back).</summary>
public sealed record KitchenCostExpenseRef(
    Guid Id, string Number, string Status, decimal Amount, bool NeedsReview, bool Reversed, DateTime? ApprovedAtUtc);

/// <summary>An expense made from a purchase receipt (<see cref="SourceReceiptId"/>). Status is the
/// Finance status name (Draft, PendingApproval, Approved, Rejected, Cancelled); <see cref="Reversed"/> = an approved reversal exists.</summary>
public sealed record KitchenExpenseRef(
    Guid Id, string Number, Guid SourceReceiptId, string Status, decimal Amount, bool NeedsReview, bool Reversed,
    DateTime CreatedAtUtc, DateTime? ApprovedAtUtc);
