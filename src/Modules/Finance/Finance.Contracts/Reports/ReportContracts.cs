using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Finance.Contracts.Reports;

// F8 - plan §5 (FR-41..47). Every report reads Approved money only (the ledger holds nothing else); the register is the one
// that lists every status. All are fund-scoped. `?format=csv` on the endpoint needs Finance.Reports.Export.

public sealed record CategoryAmount(Guid? CategoryId, string? CategoryNameAr, decimal Amount);

/// <summary>Fund statement. Identity: Opening + NewAccountOpenings + Income − Expense + TransfersIn − TransfersOut
/// + AdjustmentsIn − AdjustmentsOut + ReversalsIn − ReversalsOut = Closing = Σ ledger ≤ To. Every amount is positive; the
/// direction is in the name. Inter-fund transfers are the subset of the transfers whose document is inter-fund.</summary>
public sealed record FundStatement(
    Guid FundId, string FundNameAr, string FundKind, DateOnly From, DateOnly To, decimal Opening, decimal NewAccountOpenings,
    decimal Income, decimal Expense, decimal TransfersIn, decimal TransfersOut, decimal InterFundIn, decimal InterFundOut,
    decimal AdjustmentsIn, decimal AdjustmentsOut, decimal ReversalsIn, decimal ReversalsOut, decimal Closing,
    IReadOnlyList<CategoryAmount> IncomeByCategory, IReadOnlyList<CategoryAmount> ExpenseByCategory,
    IReadOnlyList<AccountMovement> Accounts);

/// <summary>One account's movement over a period: opening (Σ ledger before From), in, out, closing (Σ ledger ≤ To).</summary>
public sealed record AccountMovement(
    Guid AccountId, string Number, string NameAr, string Type, Guid FundId, decimal Opening, decimal In, decimal Out, decimal Closing, int Rows);

public sealed record GetFundStatementQuery(Guid FundId, DateOnly From, DateOnly To) : IQuery<FundStatement>;

/// <summary>One ledger row with its running balance. The last row's <c>Running</c> = the statement's closing = Σ ledger ≤ To.</summary>
public sealed record AccountStatementRow(
    Guid LedgerEntryId, DateOnly Date, string EntryType, decimal Amount, decimal Running, Guid? TransactionId, string? Number,
    string? TransactionType, string? CategoryNameAr, string? CounterpartyAr, string? Reference);

public sealed record AccountStatement(
    Guid AccountId, string Number, string NameAr, string Type, Guid FundId, DateOnly From, DateOnly To, decimal Opening, decimal Closing,
    IReadOnlyList<AccountStatementRow> Rows, int TotalCount, int Page, int PageSize);

public sealed record GetAccountStatementQuery(Guid AccountId, DateOnly From, DateOnly To, int Page, int PageSize, bool Export) : IQuery<AccountStatement>;

public sealed record AccountBalance(Guid AccountId, string Number, string NameAr, string Type, bool IsActive, decimal Balance);

public sealed record FundBalance(Guid FundId, string FundNameAr, string FundKind, decimal Cash, decimal Bank, decimal Total, IReadOnlyList<AccountBalance> Accounts);

/// <summary>Balances as of a date (Σ ledger ≤ AsOf per account), grouped by fund and type.</summary>
public sealed record BalancesReport(DateOnly AsOf, decimal CashTotal, decimal BankTotal, decimal Total, IReadOnlyList<FundBalance> Funds);

public sealed record GetBalancesQuery(DateOnly? AsOf, Guid? FundId) : IQuery<BalancesReport>;

/// <summary>Cash movement / bank movement: the account movement restricted to one account type (FR-43/44).</summary>
public sealed record MovementReport(string AccountType, DateOnly From, DateOnly To, decimal Opening, decimal In, decimal Out, decimal Closing, IReadOnlyList<AccountMovement> Accounts);

public sealed record GetMovementReportQuery(string AccountType, DateOnly From, DateOnly To, Guid? FundId) : IQuery<MovementReport>;

/// <summary>Income &amp; expense by category × month (transfers and adjustments excluded, FR-21). <c>Amount</c> is the
/// gross approved income or expense; <c>Reversed</c> the approved reversals of documents of that category in the month.
/// Totals equal the fund statement's Income/Expense.</summary>
public sealed record IncomeExpenseRow(Guid? CategoryId, string? CategoryNameAr, string Direction, string Month, decimal Amount, decimal Reversed);

public sealed record IncomeExpenseGroup(Guid Id, string NameAr, decimal Income, decimal Expense);

public sealed record IncomeExpenseReport(
    DateOnly From, DateOnly To, decimal Income, decimal Expense, decimal ReversedIncome, decimal ReversedExpense,
    IReadOnlyList<IncomeExpenseRow> Rows, IReadOnlyList<IncomeExpenseGroup> ByFund, IReadOnlyList<IncomeExpenseGroup> ByAccount);

public sealed record GetIncomeExpenseQuery(DateOnly From, DateOnly To, Guid? FundId, Guid? AccountId, Guid? CategoryId, Guid? KitchenId) : IQuery<IncomeExpenseReport>;

public sealed record KitchenAmount(Guid? Id, string? NameAr, decimal Amount);

/// <summary>Kitchen report (FR-27): the Kitchen fund's funding received (inter-fund transfers in), expenses by category, by
/// kitchen and by season, the automatic drafts still open and those needing review, and the fund's balance at To. With no
/// kitchen/season filter, <c>Expense</c> equals the Kitchen-fund statement's Expense.</summary>
public sealed record KitchenReport(
    Guid FundId, DateOnly From, DateOnly To, decimal FundingReceived, decimal Expense, IReadOnlyList<CategoryAmount> ExpenseByCategory,
    IReadOnlyList<KitchenAmount> ByKitchen, IReadOnlyList<KitchenAmount> BySeason, int OpenAutoDrafts, decimal OpenAutoDraftsAmount,
    int NeedsReview, decimal Balance,
    // RV5 (FIN-F4): appended - money a reversal took back, in the same period and filters. Expense and FundingReceived stay
    // gross (so they still equal the fund statement's Expense / TransferIn); net = gross - reversed.
    decimal ExpenseReversed = 0m, decimal FundingReversed = 0m);

public sealed record GetKitchenReportQuery(DateOnly From, DateOnly To, Guid? KitchenId, Guid? SeasonId) : IQuery<KitchenReport>;

/// <summary>Sponsorships report (FR-46), per sponsorship / sponsor / beneficiary. Every figure comes from
/// <c>SponsorshipTotalsCalculator</c>; a group sums its sponsorships and recomputes the rate the same way.</summary>
/// <summary>BS-A8 (review L6): <see cref="StartDate"/>, <see cref="EndDate"/> and <see cref="IsOpenEnded"/> are filled only when
/// the report is grouped by sponsorship (omitted from the JSON otherwise); the CSV adds them in that grouping.</summary>
public sealed record SponsorshipReportRow(
    Guid Id, string NameAr, int Sponsorships, decimal Expected, decimal DueToDate, decimal Received, decimal Remaining, decimal Overdue,
    int OverdueCount, decimal Credit, decimal CollectionRate,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? StartDate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? EndDate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? IsOpenEnded = null,
    decimal MonthlyAmount = 0, int MonthlySponsorships = 0);

/// <remarks>SPM (S5): <see cref="SponsorshipReportRow.MonthlyAmount"/> / <see cref="SponsorshipReportRow.MonthlySponsorships"/>
/// are appended (additive): the Σ monthly amount and the count of the group's Monthly-model sponsorships (their legacy
/// installment columns stay as they were for converted rows, 0 for new ones).</remarks>
public sealed record SponsorshipReport(string GroupBy, SponsorshipReportRow Total, IReadOnlyList<SponsorshipReportRow> Rows);

public sealed record GetSponsorshipReportQuery(string? GroupBy, string? Status, Guid? SponsorId, Guid? FamilyId, int? Page = null, int? PageSize = null) : IQuery<SponsorshipReport>;

/// <summary>Overdue aging: open, not fully paid installments past due + the sponsor's grace days, bucketed by days past
/// that point (1-30 / 31-60 / 61-90 / 90+).</summary>
/// <summary>One late installment (R-S4). BS-A9: <see cref="SponsorSupplierId"/> and <see cref="SponsorPhone"/> are appended;
/// <see cref="DueDate"/> is the late month. FIX-S1: a Monthly late sponsor-month is a row of its own with <see cref="Model"/> 2,
/// <see cref="Month"/> the month, <see cref="DueDate"/> its first day, <see cref="SeqNo"/> 0 and <see cref="Sponsorships"/> the
/// Monthly sponsorships counting in that month (numbers and families joined with «، »; <see cref="SponsorshipId"/> is the one
/// sponsorship when there is exactly one, else <see cref="Guid.Empty"/>).</summary>
public sealed record OverdueInstallmentRow(
    Guid SponsorshipId, string SponsorshipNumber, string SponsorNameAr, string FamilyNameAr, int SeqNo, DateOnly DueDate, int GraceDays,
    int DaysOverdue, string Bucket, decimal Outstanding, Guid SponsorSupplierId, string? SponsorPhone, int Model = 1, DateOnly? Month = null,
    int Sponsorships = 1);

public sealed record AgingBucket(string Bucket, int Count, decimal Amount);

public sealed record OverdueAgingReport(DateOnly AsOf, IReadOnlyList<AgingBucket> Buckets, int Count, decimal Amount, IReadOnlyList<OverdueInstallmentRow> Rows);

public sealed record GetOverdueAgingQuery(Guid? SponsorId, int? Page = null, int? PageSize = null, Guid? FundId = null) : IQuery<OverdueAgingReport>;

/// <summary>The register: every document in any status, with who did what and when.</summary>
public sealed record RegisterRow(
    Guid Id, string Number, string Type, string Status, DateOnly Date, decimal Amount, string FundNameAr, string? AccountNameAr,
    string? CategoryNameAr, bool IsSystemGenerated, bool NeedsReview,
    string? CreatedByAr, DateTime CreatedAtUtc, string? SubmittedByAr, DateTime? SubmittedAtUtc, string? ApprovedByAr, DateTime? ApprovedAtUtc,
    string? RejectedByAr, DateTime? RejectedAtUtc, string? CancelledByAr, DateTime? CancelledAtUtc);

public sealed record RegisterPage(IReadOnlyList<RegisterRow> Rows, int TotalCount, int Page, int PageSize);

public sealed record GetRegisterQuery(
    DateOnly? From, DateOnly? To, string? Type, string? Status, Guid? FundId, Guid? AccountId, Guid? CategoryId, Guid? KitchenId,
    Guid? SeasonId, int Page, int PageSize, bool Export) : IQuery<RegisterPage>;

public sealed record StaleAccount(Guid AccountId, string Number, string NameAr, string Type, DateOnly? LastReconciled);

/// <summary>The finance dashboard (plan §5). FIX-S1: <see cref="OverdueInstallments"/> / <see cref="OverdueAmount"/> count the
/// late legacy installments AND the late Monthly sponsor-months; the appended <see cref="OverdueSponsorMonths"/> /
/// <see cref="OverdueSponsorMonthsAmount"/> are the Monthly part.</summary>
public sealed record FinanceDashboard(
    IReadOnlyList<FundBalance> Funds, decimal CashTotal, decimal BankTotal, int PendingApprovals, decimal PendingApprovalsAmount,
    int OverdueInstallments, decimal OverdueAmount, int DraftsAwaitingAccount, decimal DraftsAwaitingAccountAmount, int NeedsReview,
    IReadOnlyList<StaleAccount> AccountsNotReconciled, int OverdueSponsorMonths = 0, decimal OverdueSponsorMonthsAmount = 0m);

/// <summary>FIX-S1: the «الكفالات» overdue badge (<c>fOver</c>) - the dashboard tile's figures for a Sponsorships.View caller:
/// late legacy installments plus late Monthly sponsor-months, fund-scoped.</summary>
public sealed record SponsorshipOverdueCount(int Count, decimal Amount, int Installments, int SponsorMonths, decimal SponsorMonthsAmount);

public sealed record GetSponsorshipOverdueCountQuery(Guid? FundId = null) : IQuery<SponsorshipOverdueCount>;

public sealed record GetFinanceDashboardQuery : IQuery<FinanceDashboard>;
