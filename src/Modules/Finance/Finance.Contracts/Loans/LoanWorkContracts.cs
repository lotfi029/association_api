using BuildingBlocks.Messaging;

namespace Finance.Contracts.Loans;

// ---------------- R2-FIX-1 (A-2): «تنتظر اعتمادك» ----------------

/// <summary>A loan payout Expense waiting for approval (Transactions.Approve). <see cref="CanApprove"/> is false when it is
/// the caller's own and <c>Finance.RequireDifferentApprover</c> is on.</summary>
public sealed record PendingLoanPayout(
    Guid TransactionId, string Number, DateOnly Date, Guid LoanId, string LoanNumber, string BorrowerName, decimal Amount,
    int InstallmentCount, decimal InstallmentAmount, bool CanApprove);

/// <summary>A loan collection Income waiting for approval (Transactions.Approve). <see cref="Sentence"/> /
/// <see cref="Coverage"/> are what it would cover if the loan's pending collections were approved in creation order (S1);
/// <see cref="OtherPendingOnLoan"/> counts the loan's other pending collections.</summary>
public sealed record PendingLoanCollection(
    Guid TransactionId, string Number, DateOnly Date, Guid LoanId, string LoanNumber, string BorrowerName, decimal Amount,
    decimal ScheduledInstallment, IReadOnlyList<CoverageLineItem> Coverage, string Sentence, bool NeedsReview, int OtherPendingOnLoan,
    bool CanApprove);

/// <summary>An approved, not reversed collection still flagged NeedsReview - the «تمت المراجعة» list (Loans.Approve; the
/// review has no maker-checker, so <see cref="CanApprove"/> is true).</summary>
public sealed record ReviewPendingCollection(
    Guid TransactionId, string Number, DateOnly Date, Guid LoanId, string LoanNumber, string BorrowerName, decimal Amount,
    decimal ScheduledInstallment, string? Reason, bool CanApprove);

/// <summary>One of the borrower's other live loans (Draft … WrittenOff, not Cancelled), as the concurrent approval shows it.</summary>
public sealed record BorrowerOtherLoan(Guid LoanId, string Number, string Status, decimal NetDue, decimal Remaining);

/// <summary>A concurrent loan AwaitingApproval (D-R2-6, Loans.Approve), with the borrower's other live loans.
/// <see cref="CanApprove"/> is false when the caller registered it and <c>Finance.RequireDifferentApprover</c> is on.</summary>
public sealed record PendingConcurrentLoan(
    Guid LoanId, string Number, Guid BorrowerId, string BorrowerName, string ProductNameAr, decimal Amount, decimal NetDue,
    DateOnly RegistrationDate, bool IsOpeningBalance, IReadOnlyList<BorrowerOtherLoan> OtherLoans, bool CanApprove);

/// <summary>A loan write-off (E5 on a loan) Pending (Entries.Approve). <see cref="RemainingNow"/> is the loan's balance now;
/// <see cref="Stale"/> when it no longer equals the entry's amount or the loan is no longer Active (approval would answer
/// 409 <c>Loan.WriteOffStale</c>). A write-off always needs a different approver, so the caller's own is
/// <see cref="CanApprove"/> false.</summary>
public sealed record PendingLoanWriteOff(
    Guid EntryId, string Number, DateOnly Date, Guid LoanId, string LoanNumber, string BorrowerName, decimal Amount, decimal RemainingNow,
    bool Stale, bool CanApprove);

/// <summary>
/// <c>GET /api/finance/loans/pending</c>: the loan work waiting for the caller, fund-scoped. A section is null when the
/// caller lacks its permission: <see cref="Payouts"/> and <see cref="Collections"/> need Transactions.Approve,
/// <see cref="Reviewed"/> and <see cref="ConcurrentLoans"/> Loans.Approve, <see cref="WriteOffs"/> Entries.Approve.
/// <see cref="Count"/> = the rows the caller can act on (<c>CanApprove</c>) in the sections they hold.
/// </summary>
public sealed record LoanPendingWork(
    IReadOnlyList<PendingLoanPayout>? Payouts, IReadOnlyList<PendingLoanCollection>? Collections, IReadOnlyList<ReviewPendingCollection>? Reviewed,
    IReadOnlyList<PendingConcurrentLoan>? ConcurrentLoans, IReadOnlyList<PendingLoanWriteOff>? WriteOffs, int Count);

public sealed record GetLoanPendingWorkQuery : IQuery<LoanPendingWork>;

/// <summary><c>GET /api/finance/loans/pending/count</c> - the nav badge.</summary>
public sealed record LoanPendingCount(int Count);

// ---------------- R2-FIX-1 (A-3): «التحصيلات» ----------------

/// <summary>
/// One loan collection (an Income with a LoanId), as the sheet's «التحصيلات» register lists it. <see cref="InstallmentNo"/>
/// is the first installment its LIVE allocations cover (null when it has none - pending, rejected, cancelled, reversed);
/// <see cref="ScheduledInstallment"/> the loan's installment; <see cref="Check"/> <c>Ok</c> or <c>AmountDiffers</c> - the
/// preview's codes (R2-FIX-2 F-5); <c>AmountDiffers</c> = saved with «المبلغ يختلف عن القسط»; <see cref="Status"/> the document
/// status (Draft / PendingApproval / Approved / Rejected / Cancelled); <see cref="Reversed"/> when an approved reversal undid it.
/// </summary>
public sealed record LoanCollectionRow(
    Guid TransactionId, string Number, DateOnly Date, Guid LoanId, string LoanNumber, Guid BorrowerId, string BorrowerName, string NationalId,
    Guid VillageId, string VillageNameAr, int? InstallmentNo, decimal Amount, decimal ScheduledInstallment, string Check, string Status,
    bool NeedsReview, bool Reversed);

public sealed record LoanCollectionPage(IReadOnlyList<LoanCollectionRow> Items, int TotalCount, int Page, int PageSize);

/// <summary>Filters, all optional: the document date range (inclusive), the document <see cref="Status"/> by name,
/// <see cref="NeedsReview"/>, the borrower's center / village, and a search over the borrower's name and national ID, the
/// loan number and the document number. Newest first; <see cref="Page"/> is 1-based, <see cref="PageSize"/> 1–200.</summary>
public sealed record GetLoanCollectionsQuery(
    DateOnly? From, DateOnly? To, string? Status, bool? NeedsReview, Guid? CenterId, Guid? VillageId, string? Search, int Page, int PageSize)
    : IQuery<LoanCollectionPage>;
