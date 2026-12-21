using BuildingBlocks.Messaging;

namespace Finance.Contracts.Needs;

// NWF N3 (04 "Finance (expenses made from needs)"): «تنفيذ» of money needs. The answer has the same shape as Inventory's
// presses (made / refused per need); a need the caller can't read is refused as Need.NotFound with no number.

/// <summary>One expense the press made. <see cref="DocType"/> is <c>Expense</c>; <see cref="Status"/> is <c>Approved</c>
/// (posted) or <c>Draft</c> (D24, «بانتظار الإكمال»).</summary>
public sealed record NeedExpenseDocument(string DocType, Guid Id, string Number, string Status, IReadOnlyList<Guid> NeedIds);

/// <summary>A need the press did not act on: the error code and its Arabic text; <see cref="Number"/> is null for a need
/// the caller can't read.</summary>
public sealed record NeedExpenseRefusal(Guid NeedId, string? Number, string Code, string Detail, IReadOnlyDictionary<string, object?>? Extensions = null);

public sealed record NeedExpenseResult(IReadOnlyList<NeedExpenseDocument> Made, IReadOnlyList<NeedExpenseRefusal> Refused);

/// <summary>POST /api/finance/expenses/from-needs: one expense per (family, account, expense category).</summary>
public sealed record ExpenseFromNeedsCommand(IReadOnlyList<Guid> NeedIds) : ICommand<NeedExpenseResult>;

/// <summary>One expense's unit of work, run in its own scope and transaction (a failure rolls back that unit only). Never
/// mapped to a route.</summary>
public sealed record NeedExpenseUnitCommand(Guid FamilyId, Guid AccountId, Guid CategoryId, IReadOnlyList<Guid> NeedIds)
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
