using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Finance.Contracts.Reports;

// F8 - plan §5 (FR-41..47). Every report reads Approved money only (the ledger holds nothing else); the register is the one
// that lists every status. All are fund-scoped. `?format=csv` on the endpoint needs Finance.Reports.Export.

public sealed record CategoryAmount(Guid? CategoryId, string? CategoryNameAr, decimal Amount);

/// <summary>Fund statement. Identity: Opening + NewAccountOpenings + Income − Expense + TransfersIn − TransfersOut
/// + AdjustmentsIn − AdjustmentsOut + ReversalsIn − ReversalsOut = Closing = Σ ledger ≤ To. Every amount is positive; the
/// direction is in the name. Inter-fund transfers are the subset of the transfers whose document is inter-fund. Every figure is
/// the fund's own movements; <c>Accounts</c> is the FUND'S PART of each account it has a movement on or owns, so its lines add
/// up to Opening and Closing.</summary>
public sealed record FundStatement(
    Guid FundId, string FundNameAr, string FundKind, DateOnly From, DateOnly To, decimal Opening, decimal NewAccountOpenings,
    decimal Income, decimal Expense, decimal TransfersIn, decimal TransfersOut, decimal InterFundIn, decimal InterFundOut,
    decimal AdjustmentsIn, decimal AdjustmentsOut, decimal ReversalsIn, decimal ReversalsOut, decimal Closing,
    IReadOnlyList<CategoryAmount> IncomeByCategory, IReadOnlyList<CategoryAmount> ExpenseByCategory,
    IReadOnlyList<AccountMovement> Accounts);

/// <summary>One account's movement over a period: opening (Σ ledger before From), in, out, closing (Σ ledger ≤ To). In a report on
/// one fund (the fund statement, a movement report with a fund) every figure is that FUND'S PART of the account and
/// <c>FundId</c> is that fund. In a movement report without a fund they are the ACCOUNT'S OWN - all funds, equal to its
/// statement - and <c>FundId</c> is null.</summary>
public sealed record AccountMovement(
    Guid AccountId, string Number, string NameAr, string Type, Guid? FundId, decimal Opening, decimal In, decimal Out, decimal Closing, int Rows);

public sealed record GetFundStatementQuery(Guid FundId, DateOnly From, DateOnly To) : IQuery<FundStatement>;

/// <summary>One ledger row with the balance after it, the same in either order. The newest row's <c>Running</c> = the
/// statement's closing = Σ ledger ≤ To. <c>OtherFund</c>: the movement's document is outside the caller's funds - the row
/// keeps its date, kind and amounts, <c>CounterpartyAr</c> says «حركة من صندوق آخر» and the rest is null. <c>FundNameAr</c>: whose
/// money moved. An opening balance has no document to open, so its row says who entered it (<c>EnteredByNameAr</c>) and when
/// (<c>EnteredAtUtc</c>); null on every other row.</summary>
public sealed record AccountStatementRow(
    Guid LedgerEntryId, DateOnly Date, string EntryType, decimal Amount, decimal Running, Guid? TransactionId, string? Number,
    string? TransactionType, string? CategoryNameAr, string? CounterpartyAr, string? Reference,
    bool OtherFund = false, string? EnteredByNameAr = null, DateTime? EnteredAtUtc = null, string? FundNameAr = null);

public sealed record AccountStatement(
    Guid AccountId, string Number, string NameAr, string Type, DateOnly From, DateOnly To, decimal Opening, decimal Closing,
    IReadOnlyList<AccountStatementRow> Rows, int TotalCount, int Page, int PageSize);

/// <summary><c>Sort</c>: <c>date</c> (the default, oldest first) or <c>-date</c>.</summary>
public sealed record GetAccountStatementQuery(
    Guid AccountId, DateOnly From, DateOnly To, int Page, int PageSize, bool Export, string? Sort = null) : IQuery<AccountStatement>;

/// <summary>An account inside a <see cref="FundBalance"/>. <c>Balance</c> is that FUND'S PART of it, not the account's own balance
/// (<c>AccountSummary.Balance</c>): an account two funds use is listed under each, and the parts add up to its balance. A part
/// may be below zero.</summary>
public sealed record AccountBalance(Guid AccountId, string Number, string NameAr, string Type, bool IsActive, decimal Balance);

/// <summary>A fund's balance: the sum of its own movements, cash and bank by the type of the account each one is on.
/// <c>Accounts</c>: those it has a movement on, and those that belong to it today; their lines add up to <c>Total</c>.
/// <para>In every report by fund, a fund's line has the money of the programs' pockets inside it, and each pocket follows with its own line
/// and <c>ParentFundId</c>: that line is a part of the fund's, so a total never adds it again.</para></summary>
public sealed record FundBalance(Guid FundId, string FundNameAr, string FundKind, decimal Cash, decimal Bank, decimal Total, IReadOnlyList<AccountBalance> Accounts,
    Guid? ParentFundId = null);

/// <summary>Balances as of a date (Σ ledger ≤ AsOf per fund and account), grouped by fund and type.</summary>
public sealed record BalancesReport(DateOnly AsOf, decimal CashTotal, decimal BankTotal, decimal Total, IReadOnlyList<FundBalance> Funds);

public sealed record GetBalancesQuery(DateOnly? AsOf, Guid? FundId) : IQuery<BalancesReport>;

/// <summary>Cash movement / bank movement: the account movement restricted to one account type (FR-43/44). Without a fund each line
/// is the account's own; with one it is that fund's part, and the totals are the fund's cash or bank.</summary>
public sealed record MovementReport(string AccountType, DateOnly From, DateOnly To, decimal Opening, decimal In, decimal Out, decimal Closing, IReadOnlyList<AccountMovement> Accounts);

public sealed record GetMovementReportQuery(string AccountType, DateOnly From, DateOnly To, Guid? FundId) : IQuery<MovementReport>;

/// <summary>Income &amp; expense by category × month (transfers and adjustments excluded, FR-21). <c>Amount</c> is the
/// gross approved income or expense; <c>Reversed</c> the approved reversals of documents of that category in the month.
/// Totals equal the fund statement's Income/Expense.</summary>
public sealed record IncomeExpenseRow(Guid? CategoryId, string? CategoryNameAr, string Direction, string Month, decimal Amount, decimal Reversed);

public sealed record IncomeExpenseGroup(Guid Id, string NameAr, decimal Income, decimal Expense, Guid? ParentFundId = null);

public sealed record IncomeExpenseReport(
    DateOnly From, DateOnly To, decimal Income, decimal Expense, decimal ReversedIncome, decimal ReversedExpense,
    IReadOnlyList<IncomeExpenseRow> Rows, IReadOnlyList<IncomeExpenseGroup> ByFund, IReadOnlyList<IncomeExpenseGroup> ByAccount);

public sealed record GetIncomeExpenseQuery(DateOnly From, DateOnly To, Guid? FundId, Guid? AccountId, Guid? CategoryId) : IQuery<IncomeExpenseReport>;

/// <summary>One fund of «ملخص الحسابات» over the period: <c>Opening</c> + <c>Net</c> + <c>Other</c> = <c>Closing</c>.
/// <c>Net</c> = <c>Income</c> − <c>Expense</c>; <c>Other</c> is every other movement: transfers, loans, count differences,
/// starting balances, and a reversed document and its reversal, each on its own date.</summary>
public sealed record SummaryFund(
    Guid FundId, string FundNameAr, decimal Opening, decimal Income, decimal Expense, decimal Net, decimal Other, decimal Closing,
    Guid? ParentFundId = null);

public sealed record SummaryTotal(decimal Opening, decimal Income, decimal Expense, decimal Net, decimal Other, decimal Closing);

/// <summary>One account of the summary: <c>Opening</c> and <c>Closing</c> are the part of the funds shown, NOT the account's own
/// balance.</summary>
public sealed record SummaryAccount(Guid AccountId, string Number, string NameAr, string Type, decimal Opening, decimal Closing);

/// <summary><c>Required</c>: the installments due in the period; <c>Collected</c>: the collections dated in it and not reversed;
/// <c>Difference</c> = Required − Collected, below zero when more was collected.</summary>
public sealed record SummaryLoans(decimal Required, decimal Collected, decimal Difference);

/// <summary>«ملخص الحسابات». Opening is the balance before <c>From</c>, closing the balance at the end of <c>To</c> - never
/// today's. The accounts add up to <c>Total</c>. <c>Loans</c> is null when the caller may not see the loan fund's figures, or asked
/// for another fund.</summary>
public sealed record SummaryReport(
    DateOnly From, DateOnly To, IReadOnlyList<SummaryFund> Funds, SummaryTotal Total, IReadOnlyList<SummaryAccount> Accounts,
    decimal CashOpening, decimal CashClosing, decimal BankOpening, decimal BankClosing, SummaryLoans? Loans);

public sealed record GetSummaryReportQuery(DateOnly From, DateOnly To, Guid? FundId) : IQuery<SummaryReport>;

/// <summary>Production fund report (FR-27; PNK D14): one fund's funding received (inter-fund transfers in), expenses by
/// category, the automatic drafts still open and those needing review, and the fund's balance at To. <c>Expense</c> equals
/// the fund statement's Expense. No fund named = the system Kitchen fund.</summary>
public sealed record KitchenReport(
    Guid FundId, DateOnly From, DateOnly To, decimal FundingReceived, decimal Expense, IReadOnlyList<CategoryAmount> ExpenseByCategory,
    int OpenAutoDrafts, decimal OpenAutoDraftsAmount,
    int NeedsReview, decimal Balance,
    // RV5 (FIN-F4): appended - money a reversal took back, in the same period and filters. Expense and FundingReceived stay
    // gross (so they still equal the fund statement's Expense / TransferIn); net = gross - reversed.
    decimal ExpenseReversed = 0m, decimal FundingReversed = 0m);

public sealed record GetKitchenReportQuery(DateOnly From, DateOnly To, Guid? FundId) : IQuery<KitchenReport>;

/// <summary>The register: every document in any status, with its source («المصدر») and who did what and when.</summary>
public sealed record RegisterRow(
    Guid Id, string Number, string Type, string Status, DateOnly Date, decimal Amount, string FundNameAr, string? AccountNameAr,
    string? CategoryNameAr, bool IsSystemGenerated, bool NeedsReview,
    string? CreatedByAr, DateTime CreatedAtUtc, string? SubmittedByAr, DateTime? SubmittedAtUtc, string? ApprovedByAr, DateTime? ApprovedAtUtc,
    string? RejectedByAr, DateTime? RejectedAtUtc, string? CancelledByAr, DateTime? CancelledAtUtc, string Source);

public sealed record RegisterPage(IReadOnlyList<RegisterRow> Rows, int TotalCount, int Page, int PageSize);

public sealed record GetRegisterQuery(
    DateOnly? From, DateOnly? To, string? Type, string? Status, Guid? FundId, Guid? AccountId, Guid? CategoryId,
    int Page, int PageSize, bool Export, string? Sort = null, string? Source = null) : IQuery<RegisterPage>;

public sealed record StaleAccount(Guid AccountId, string Number, string NameAr, string Type, DateOnly? LastReconciled);

/// <summary>The finance dashboard (plan §5).</summary>
public sealed record FinanceDashboard(
    IReadOnlyList<FundBalance> Funds, decimal CashTotal, decimal BankTotal, int PendingApprovals, decimal PendingApprovalsAmount,
    int DraftsAwaitingAccount, decimal DraftsAwaitingAccountAmount, int NeedsReview, IReadOnlyList<StaleAccount> AccountsNotReconciled);

public sealed record GetFinanceDashboardQuery : IQuery<FinanceDashboard>;
