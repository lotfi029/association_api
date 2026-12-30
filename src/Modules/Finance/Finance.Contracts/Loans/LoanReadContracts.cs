using BuildingBlocks.Messaging;

namespace Finance.Contracts.Loans;

/// <summary>
/// The sheet's columns, computed on read by <c>LoanMath</c> (D-R2-11, analysis §3.1): <see cref="Collected"/> S,
/// <see cref="Remaining"/> T, <see cref="PaidCount"/> Q (installments fully covered by amount), <see cref="DueToDate"/> V,
/// <see cref="Late"/> W, <see cref="RequiredThisMonth"/> X, <see cref="AmountThisMonth"/> Y, <see cref="PaidThisMonth"/> Z,
/// <see cref="FirstUnpaid"/> AA, <see cref="LastInstallmentDate"/> AB. <see cref="DisplayStatus"/> is <c>NotStarted</c>
/// «لم يبدأ», <c>Regular</c> «منتظم», <c>Late</c> «متأخر», <c>Paid</c> «مسدد بالكامل», <c>WrittenOff</c> «معفى» or
/// <c>Cancelled</c> «ملغي». <see cref="PaymentRatio"/> is a fraction (0.3333 = 33.33 %). <see cref="DueSoon"/>, in the list only: none is
/// late, and one is due within the days of the notification of installments.
/// </summary>
public sealed record LoanFiguresDto(
    decimal Collected, decimal Remaining, int PaidCount, int RemainingCount, decimal PaymentRatio, int DueToDate, int Late,
    int RequiredThisMonth, decimal AmountThisMonth, decimal PaidThisMonth, DateOnly? FirstUnpaid, DateOnly LastInstallmentDate,
    string DisplayStatus, bool? DueSoon = null);

/// <summary>One row of the loan sheet (SR-5.8): the borrower, the copied terms, the stored lifecycle <see cref="Status"/>
/// (<c>Draft</c>, <c>AwaitingApproval</c>, <c>PayoutPending</c>, <c>Active</c>, <c>Paid</c>, <c>WrittenOff</c>,
/// <c>Cancelled</c>) and the computed <see cref="Figures"/>.</summary>
public sealed record LoanListItem(
    Guid Id, string Number, Guid BorrowerId, string BorrowerName, string NationalId, string? Phone, Guid CenterId, string CenterNameAr,
    Guid VillageId, string VillageNameAr, Guid ProjectId, string ProjectNameAr, Guid ProductId, string ProductNameAr,
    decimal Amount, decimal DiscountRate, decimal DiscountAmount, decimal NetDue, int InstallmentCount, decimal InstallmentAmount,
    decimal LastInstallmentAmount, DateOnly RegistrationDate, DateOnly? ExecutionDateOverride, DateOnly ExecutionDate, string Status,
    bool IsConcurrent, decimal WrittenOffAmount, string? GuarantorName, string? GuarantorNationalId, string? GuarantorPhone,
    Guid? PayoutTransactionId, LoanFiguresDto Figures, bool IsOpeningBalance = false, DateOnly? OpeningAsOfDate = null,
    Guid? CreatedBy = null, DateTime? CreatedAtUtc = null);

/// <summary>
/// SR-5.8 list. <see cref="Status"/> filters by the computed sheet status (applied after computing); <see cref="Lifecycle"/>
/// by the stored status. Search covers the borrower's name, national ID and phone and the loan number. Paged (0-based)
/// when <see cref="Page"/> is given; <see cref="Export"/> (CSV) ignores the page.
/// </summary>
public sealed record GetLoansQuery(
    Guid? CenterId, Guid? VillageId, Guid? ProjectId, Guid? ProductId, Guid? BorrowerId, string? Status, string? Lifecycle, string? Search,
    int? Page, int? PageSize, bool Export = false, bool? CreatedByMe = null) : IQuery<IReadOnlyList<LoanListItem>>;

/// <summary>One installment of the schedule with its state on read: <c>Paid</c>, <c>Partial</c>, <c>Late</c> (due before
/// today − grace and not paid), <c>Due</c> (due this month) or <c>Upcoming</c>.</summary>
public sealed record LoanInstallmentItem(int SeqNo, DateOnly DueDate, decimal Amount, decimal PaidAmount, string State);

/// <summary>SR-5.15's payments list: in collection order (<see cref="Index"/>), with the scheduled installment and the
/// sheet's check (<c>Ok</c> «✔ سليم» or <c>AmountDiffers</c> «المبلغ يختلف عن القسط»). <see cref="InstallmentNo"/>
/// (R2-FIX-1) is the first installment its LIVE allocations cover (after a re-pack, where it lies now); null when it has
/// none (pending, reversed, rejected).</summary>
public sealed record LoanPaymentItem(
    int Index, Guid TransactionId, string Number, DateOnly Date, decimal Amount, decimal Scheduled, string DocumentStatus,
    bool Reversed, bool NeedsReview, string? Notes, string Check, int? InstallmentNo = null);

public sealed record LoanContactItem(
    Guid Id, string Reason, string Outcome, DateOnly? FollowUpOn, string? Note, Guid ContactedBy, string ContactedByName, DateTime ContactedAtUtc);

/// <summary>association_docs#140 «إعفاء»: one write-off of the loan. The file is at
/// <c>GET /loans/{id}/write-offs/{writeOffId}/attachment</c>. <see cref="Reversal"/> is null while it stands.</summary>
public sealed record LoanWriteOffItem(
    Guid Id, DateOnly Date, decimal Amount, string Reason, bool HasAttachment, string? AttachmentFileName, Guid WrittenOffBy,
    string WrittenOffByName, DateTime WrittenOffAtUtc, LoanWriteOffReversalItem? Reversal);

public sealed record LoanWriteOffReversalItem(DateOnly Date, string Reason, Guid ReversedBy, string ReversedByName, DateTime ReversedAtUtc);

/// <summary>SR-5.15 account statement / loan detail: the sheet row, the full schedule, the payments and the contacts.
/// R2-FIX-1 (I-1, S3): an opening loan carries <see cref="OpeningCollected"/> (Σ its live opening allocations) and
/// <see cref="OpeningAsOfDate"/>, and the statement's first line <see cref="OpeningLine"/> «محصّل قبل البدء — 3600 حتى
/// 2026-10-05»; 0 / null / null otherwise. Opening + the approved, not reversed payments = the collected total.
/// <see cref="WriteOffs"/>: every write-off of the loan, newest first; empty when there is none.
/// association_docs#154: <see cref="PayoutNumber"/>, <see cref="PayoutAccountId"/>, <see cref="PayoutAccountNameAr"/> and
/// <see cref="PayoutDate"/> are the payout document's, waiting (the loan is PayoutPending) or posted; null when there is none.</summary>
public sealed record LoanDetail(
    LoanListItem Loan, string? PayoutNumber, string? CancelReason, string? Notes, IReadOnlyList<LoanInstallmentItem> Schedule,
    IReadOnlyList<LoanPaymentItem> Payments, IReadOnlyList<LoanContactItem> Contacts, IReadOnlyList<LoanWriteOffItem> WriteOffs,
    decimal OpeningCollected = 0, DateOnly? OpeningAsOfDate = null, string? OpeningLine = null,
    Guid? PayoutAccountId = null, string? PayoutAccountNameAr = null, DateOnly? PayoutDate = null);

public sealed record GetLoanQuery(Guid Id) : IQuery<LoanDetail>;

/// <summary>A borrower with all their loans; <see cref="Status"/> is the latest loan's sheet status, or <c>NoFunding</c>
/// «بدون تمويل» when there is none.</summary>
public sealed record BorrowerDetail(BorrowerItem Borrower, string Status, IReadOnlyList<LoanListItem> Loans);

public sealed record GetBorrowerQuery(Guid Id) : IQuery<BorrowerDetail>;

// ---------------- collections (§3.2) ----------------

/// <summary>R2-FIX-1 (I-5): <see cref="PaidBefore"/> is what the installment already had before this collection.</summary>
public sealed record CoverageLineItem(int SeqNo, decimal Applied, bool Completes, decimal PaidBefore = 0);

/// <summary>
/// The live preview of a collection (writes nothing): the scheduled installment and the next installment number (Q + 1),
/// what the amount covers oldest first and the Arabic sentence (e.g. «يغطي القسط 5 كاملًا و 300 من القسط 6»), the
/// installments left and the balance after, and <see cref="Check"/>: <c>Ok</c>, <c>AmountDiffers</c> (a warning - saved
/// with NeedsReview), or a blocking error code (<c>Loan.NotActive</c>, <c>Loan.NotPaidOut</c>, <c>Loan.Overpaid</c>,
/// <c>Finance.FutureDate</c>).
/// </summary>
public sealed record LoanCollectionPreview(
    decimal ScheduledInstallment, int NextInstallmentNo, IReadOnlyList<CoverageLineItem> Coverage, string Sentence,
    int InstallmentsLeftAfter, decimal Remaining, decimal PendingCollections, decimal RemainingAfter, string Check);

public sealed record PreviewLoanCollectionQuery(Guid Id, decimal Amount, DateOnly? Date) : IQuery<LoanCollectionPreview>;

/// <summary>§3.2 Create: an Income created PendingApproval (the creator is the recorder); approved like any income.</summary>
public sealed record RecordLoanCollectionCommand(Guid Id, DateOnly Date, decimal Amount, Guid AccountId, string? PaymentMethod, string? Notes)
    : ICommand<LoanCollectionResult>;

public sealed record LoanCollectionResult(Guid TransactionId, string Number, bool NeedsReview, LoanCollectionPreview Preview);

/// <summary>D-R2-13: «تمت المراجعة» - clears the loan review flag of a collection (Loans.Manage).</summary>
public sealed record ReviewLoanCollectionCommand(Guid TransactionId) : ICommand;

/// <summary>SR-5.14: a contact with the borrower. <see cref="Reason"/>: <c>Overdue</c>, <c>DueThisMonth</c>,
/// <c>EndingSoon</c>, <c>Other</c>; <see cref="Outcome"/>: <c>Promised</c>, <c>NoAnswer</c>, <c>AlreadyPaid</c>,
/// <c>TravellingOrIll</c>, <c>Refuses</c>, <c>WillRenew</c>, <c>WillStop</c>.</summary>
public sealed record AddLoanContactCommand(Guid Id, string Reason, string Outcome, DateOnly? FollowUpOn, string? Note) : ICommand<Guid>;

public sealed record GetLoanContactsQuery(Guid Id) : IQuery<IReadOnlyList<LoanContactItem>>;

// ---------------- dashboard and fund summary (SR-5.13) ----------------

public sealed record LoanOverallKpis(int Borrowers, decimal Funding, decimal NetDue, decimal Collected, decimal Remaining, decimal CollectionRate);

public sealed record LoanMonthKpis(
    int BorrowersRequired, decimal AmountRequired, decimal CollectedThisMonth, decimal Achievement, int LateBorrowers, int NeedingReview);

public sealed record LoanRequiredRow(
    Guid LoanId, string Number, string BorrowerName, string NationalId, string? Phone, string CenterNameAr, string VillageNameAr,
    string ProductNameAr, int RequiredThisMonth, int Late, decimal AmountThisMonth, decimal PaidThisMonth, DateOnly? FirstUnpaid);

public sealed record LoanGroupRow(
    Guid Id, string NameAr, int Count, decimal Funding, decimal NetDue, decimal Collected, decimal Remaining, decimal CollectionRate,
    decimal RequiredThisMonth, int Late);

public sealed record LoanMonthRow(int Year, int Month, decimal Amount, int Count);

public sealed record LoanLateRow(
    Guid LoanId, string Number, string BorrowerName, string? Phone, int Late, decimal Remaining, DateOnly? FirstUnpaid,
    string? CenterNameAr = null, string? VillageNameAr = null);

public sealed record LoanDashboard(
    DateOnly Today, LoanOverallKpis Overall, LoanMonthKpis Month, IReadOnlyList<LoanRequiredRow> RequiredThisMonth,
    IReadOnlyList<LoanGroupRow> ByCenter, IReadOnlyList<LoanGroupRow> ByVillage, IReadOnlyList<LoanGroupRow> ByProject,
    IReadOnlyDictionary<string, int> StatusCounts, IReadOnlyList<LoanMonthRow> Last12Months, IReadOnlyList<LoanLateRow> TopLate);

public sealed record GetLoanDashboardQuery(Guid? CenterId, Guid? VillageId) : IQuery<LoanDashboard>;

public sealed record LoanDonorRow(Guid? SupplierId, string Name, decimal Amount, int Count);

/// <summary>
/// The loan fund over a range (ledger-based, so it ties to the fund's cash): opening cash, donations in («تبرعات للقرض
/// الحسن»), collections, payouts, other income, other expenses (R10: «مصروفات أخرى من صندوق القرض» - AnyFund categories
/// paid from the loan fund), transfers and adjustments, reversals, closing cash. Opening + every line = closing. Plus
/// what is outstanding with borrowers, the grants (Σ discount of the loans paid out in the range), write-offs and the
/// top donors. <see cref="AccountId"/> narrows the cash lines to one account.
/// R2-FIX-1 (B2) <see cref="OpeningLoans"/> «قروض قائمة عند البدء»: what the opening loans owed at go-live (an opening
/// source of the fund, no cash out), as of <see cref="To"/>; it is part of <see cref="OutstandingWithBorrowers"/>.
/// </summary>
public sealed record LoanFundSummary(
    DateOnly From, DateOnly To, Guid? AccountId, decimal OpeningCash, decimal Donations, decimal Collections, decimal Payouts,
    decimal OtherIncome, decimal OtherExpenses, decimal TransfersAndAdjustments, decimal Reversals, decimal ClosingCash,
    decimal OutstandingWithBorrowers, decimal Grants, decimal WriteOffs, IReadOnlyList<LoanDonorRow> Donors, decimal OpeningLoans = 0);

public sealed record GetLoanFundSummaryQuery(DateOnly? From, DateOnly? To, Guid? AccountId) : IQuery<LoanFundSummary>;

/// <summary>
/// LOAN-DELIVERY (review §2.1): the facts the web needs before it opens the loan screens. <see cref="LoanFundId"/> is null
/// when the loan fund is missing or inactive (then <see cref="InScope"/> is false too). <see cref="InScope"/> is the fund
/// scope rule (AllFunds, or a FundAccess row on the loan fund). <see cref="AvailableBalance"/> is the loan fund's
/// money; <see cref="LargestAccountAvailable"/> the most one active account can pay out (balance − pending outflow, the submit-time
/// reservation). They are null, and the accounts 0, when not in scope. The setup counts are not
/// fund-scoped (their lists aren't).
/// </summary>
public sealed record LoanReadiness(
    Guid? LoanFundId, bool InScope, int ActiveAccounts, decimal? AvailableBalance, decimal? LargestAccountAvailable,
    int ActiveProducts, int CentersWithActiveVillage, int ActiveProjects);

public sealed record GetLoanReadinessQuery : IQuery<LoanReadiness>;
