using BuildingBlocks.Messaging;

namespace Finance.Contracts.Reconciliations;

/// <summary>F7 (plan §2 "Reconciliation", FR-38..40). A cash count or a bank statement check of one account as of a date.
/// OP-120: <see cref="CreatedBy"/> is the employee who prepared it.</summary>
public sealed record ReconciliationSummary(
    Guid Id, string Number, Guid AccountId, string AccountNumber, string AccountNameAr, Guid FundId, string Kind, DateOnly AsOfDate,
    string Status, decimal? SystemBalance, decimal? CountedBalance, decimal? StatementBalance, decimal? Difference,
    Guid? AdjustmentTransactionId, DateTime CreatedAtUtc, Guid? CreatedBy = null);

public sealed record ReconciliationPage(IReadOnlyList<ReconciliationSummary> Items, int TotalCount, int Page, int PageSize);

public sealed record CashCountLineItem(decimal Denomination, int Count, decimal Total);

/// <summary>A bank-ledger row of the account dated on or before the as-of date. <c>Cleared</c> = cleared by THIS
/// reconciliation; a row cleared by an earlier approved one is not a candidate at all. <c>OtherFund</c>: the movement's document is
/// outside the caller's funds, so <c>TransactionId</c> and <c>TransactionNumber</c> are null.</summary>
public sealed record ReconciliationCandidate(
    Guid LedgerEntryId, DateOnly Date, decimal Amount, string EntryType, Guid? TransactionId, string? TransactionNumber, bool Cleared,
    bool OtherFund = false);

/// <summary>The detail. The <c>Preview*</c> figures are computed now (a Draft's live numbers); the stored
/// <c>SystemBalance</c>/<c>Outstanding*</c>/<c>Difference</c> are the submit snapshot (O7).</summary>
public sealed record ReconciliationDetail(
    Guid Id, string Number, Guid AccountId, string AccountNumber, string AccountNameAr, string AccountType, Guid FundId, string Kind,
    DateOnly AsOfDate, string Status, decimal? SystemBalance, decimal? CountedBalance, decimal? StatementBalance,
    decimal OutstandingIn, decimal OutstandingOut, decimal? Difference, string? Reason, string? Notes,
    Guid? AdjustmentTransactionId, string? AdjustmentNumber,
    Guid PreparedBy, Guid? SubmittedBy, DateTime? SubmittedAtUtc, Guid? ApprovedBy, DateTime? ApprovedAtUtc,
    Guid? CancelledBy, DateTime? CancelledAtUtc, string? CancelReason,
    IReadOnlyList<CashCountLineItem> CashCount, IReadOnlyList<Guid> ClearedLedgerEntryIds,
    decimal PreviewSystemBalance, decimal PreviewOutstandingIn, decimal PreviewOutstandingOut, decimal? PreviewDifference);

public sealed record CashCountLineInput(decimal Denomination, int Count);

public sealed record CreateReconciliationCommand(Guid AccountId, string Kind, DateOnly AsOfDate, string? Notes) : ICommand<Guid>;

public sealed record SetCashCountCommand(Guid Id, IReadOnlyList<CashCountLineInput> Lines) : ICommand;

public sealed record SetStatementBalanceCommand(Guid Id, decimal StatementBalance) : ICommand;

public sealed record SetClearedItemsCommand(Guid Id, IReadOnlyList<Guid> LedgerEntryIds) : ICommand;

/// <summary><see cref="FundId"/>: the fund that takes the difference; null = the account's own, which is also the only one accepted
/// while an account belongs to one fund (409 <c>Finance.AccountFundChanged</c>).</summary>
public sealed record SubmitReconciliationCommand(Guid Id, string? Reason, Guid? FundId = null) : ICommand<ReconciliationApproved>;

public sealed record ReturnReconciliationToDraftCommand(Guid Id) : ICommand;

/// <summary>Returns the adjustment's id when a non-zero difference was posted, else null.</summary>

public sealed record ReconciliationApproved(Guid Id, decimal Difference, Guid? AdjustmentTransactionId, string? AdjustmentNumber);

public sealed record CancelReconciliationCommand(Guid Id, string? Reason) : ICommand;

public sealed record GetReconciliationsQuery(Guid? AccountId, string? Status, int Page, int PageSize, bool? CreatedByMe = null) : IQuery<ReconciliationPage>;

public sealed record GetReconciliationQuery(Guid Id) : IQuery<ReconciliationDetail>;

public sealed record GetReconciliationCandidatesQuery(Guid Id, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<ReconciliationCandidate>>;
