using BuildingBlocks.Messaging;
using Finance.Contracts.Transactions;

namespace Finance.Contracts.Needs;

// NWF N3 (04 "Finance (expenses made from needs)"): «تنفيذ» of money needs. The answer has the same shape as Inventory's
// presses (made / refused per need); a need the caller can't read is refused as Need.NotFound with no number.

/// <summary>One expense the press made. <see cref="DocType"/> is <c>Expense</c>; <see cref="Status"/> is <c>Approved</c>
/// (posted) or <c>Draft</c> (D24, «بانتظار الإكمال»).</summary>
public sealed record NeedExpenseDocument(string DocType, Guid Id, string Number, string Status, IReadOnlyList<Guid> NeedIds);

/// <summary>A need the press did not act on: the error code and its Arabic text; <see cref="Number"/> is null for a need
/// the caller can't read.</summary>
public sealed record NeedExpenseRefusal(Guid NeedId, string? Number, string Code, string Detail, IReadOnlyDictionary<string, object?>? Extensions = null);

public sealed record NeedExpenseResult(IReadOnlyList<NeedExpenseDocument> Made, IReadOnlyList<NeedExpenseRefusal> Refused)
{
    /// <summary>A preview's answer (else null): the expenses the press would make; <see cref="Made"/> is then empty.</summary>
    public IReadOnlyList<NeedExpensePlan>? Planned { get; init; }

    /// <summary>A preview's warning: the needs' fund lacks money for the total. The same fields as the 409 <c>Finance.FundShort</c>
    /// the press then answers; null when nothing is short.</summary>
    public IReadOnlyDictionary<string, object?>? FundShort { get; init; }
}

/// <summary>One expense a press would make. <see cref="Finishes"/>: it would be posted, not left a Draft. <see cref="Before"/> /
/// <see cref="After"/>: the account's balance (Transactions.Create brings Transactions.View with it, so every caller may see it).</summary>
public sealed record NeedExpensePlan(
    string DocType, Guid AccountId, string AccountNameAr, string CategoryNameAr, bool Finishes, decimal Amount, decimal Before, decimal After,
    IReadOnlyList<Guid> NeedIds);

/// <summary>What one preview has planned to pay per account so far: its units save nothing, so a later one must count it.</summary>
public sealed class NeedExpensePreview
{
    public Dictionary<Guid, decimal> Spent { get; } = [];
}

/// <summary>POST /api/finance/expenses/from-needs: one expense per (family, account, expense category).</summary>
public sealed record ExpenseFromNeedsCommand(
    IReadOnlyList<Guid> NeedIds, IReadOnlyDictionary<Guid, Guid>? Accounts = null, bool Preview = false,
    FundConsent? Consent = null) : ICommand<NeedExpenseResult>;

/// <summary>One expense's unit of work, run in its own scope and transaction (a failure rolls back that unit only).
/// <see cref="Accounts"/>: the confirmation's choice per need, used in place of the need's own account. With
/// <see cref="Consent"/> the units share one answer about the short fund. With <see cref="Preview"/> the unit stops before it writes anything. Never mapped to a route.</summary>
public sealed record NeedExpenseUnitCommand(Guid FamilyId, Guid AccountId, Guid CategoryId, IReadOnlyList<Guid> NeedIds,
    IReadOnlyDictionary<Guid, Guid>? Accounts = null, NeedExpensePreview? Preview = null, FundConsentBudget? Consent = null)
    : ICommand<NeedExpenseResult>;

/// <summary>NWF N3: one expense made from a need. <see cref="State"/>: <c>Draft</c> (also a pre-NOAPP pending one) |
/// <c>Posted</c> | <c>Reversed</c> | <c>Cancelled</c> | <c>Rejected</c>. No amount: a reader without Finance.Transactions.View
/// may hold these.</summary>
public sealed record NeedExpenseState(Guid NeedId, Guid ExpenseId, string Number, string State);

/// <summary>NWF N3 (04 "Contracts"): the expenses made from needs, for the needs board and a need's window. Batched: one
/// call per page, never per row; org-wide (a fact about the need, not the caller's funds).</summary>
public interface INeedExpenseReader
{
    Task<IReadOnlyList<NeedExpenseState>> GetAsync(IReadOnlyCollection<Guid> needIds, CancellationToken ct = default);
}
