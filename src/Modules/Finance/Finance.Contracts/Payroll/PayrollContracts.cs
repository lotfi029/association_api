using BuildingBlocks.Messaging;

namespace Finance.Contracts.Payroll;

// Rev. 2 §3.6 - payroll posting «ترحيل الرواتب» by department totals only: no employee id or name anywhere (SR-8.5).
// Status travels as its name: Draft | Posted | Reversed.

/// <summary>A Draft sheet for the month: one line per active HR department, headcount from HR, amounts and fund copied
/// from the last posted month (else 0, and the Kitchen fund for a department whose name contains «مطبخ», else General).</summary>
public sealed record CreatePayrollCommand(int Year, int Month) : ICommand<Guid>;

public sealed record PayrollLineInput(Guid DepartmentId, decimal Gross, decimal Insurance, decimal Tax, decimal Other, decimal EmployerShare, Guid FundId);

/// <summary>Draft only. Lines not listed keep their values.</summary>
public sealed record UpdatePayrollLinesCommand(Guid Id, IReadOnlyList<PayrollLineInput> Lines) : ICommand;

/// <summary>SR-8.4: "no salaries this month" - the Draft's lines are dropped and the month is Posted with no documents.</summary>
public sealed record MarkNoPayrollCommand(Guid Id) : ICommand;

public sealed record PayrollAccountInput(Guid FundId, Guid AccountId);

/// <summary>A1: one account per fund of the lines. R3: the documents are dated on the posting day.</summary>
public sealed record PostPayrollCommand(Guid Id, IReadOnlyList<PayrollAccountInput> Accounts) : ICommand<PayrollPostResult>;

public sealed record PayrollPostDocument(Guid TransactionId, string Number, Guid FundId, string FundNameAr, decimal Amount);

public sealed record PayrollPostEntry(Guid EntryId, string Number, Guid FundId, string FundNameAr, string PartyText, decimal Amount);

public sealed record PayrollPostResult(IReadOnlyList<PayrollPostDocument> Payments, IReadOnlyList<PayrollPostEntry> Owed);

/// <summary>R2: refused while a net-pay document is Approved without an approved reversal, or an owed entry has
/// settlements; otherwise pending documents are cancelled and the owed entries reversed.</summary>
public sealed record ReversePayrollCommand(Guid Id, string Reason) : ICommand;

public sealed record PayrollLineItem(
    Guid Id, Guid DepartmentId, string DepartmentName, int Headcount, decimal Gross, decimal Insurance, decimal Tax, decimal Other,
    decimal EmployerShare, decimal Net, Guid FundId, string FundNameAr, Guid? TransactionId);

public sealed record PayrollDocumentItem(Guid Id, string Number, string Kind, Guid FundId, decimal Amount, string Status, string? PartyText);

public sealed record PayrollItem(
    Guid Id, string Number, int Year, int Month, bool NoPayroll, decimal Gross, decimal Insurance, decimal Tax, decimal Other,
    decimal EmployerShare, decimal Net, string Status, DateTime? PostedAtUtc, DateTime? ReversedAtUtc, string? ReverseReason,
    IReadOnlyList<PayrollLineItem> Lines, IReadOnlyList<PayrollDocumentItem> Documents);

public sealed record GetPayrollsQuery(int? Year) : IQuery<IReadOnlyList<PayrollItem>>;

public sealed record GetPayrollQuery(Guid Id) : IQuery<PayrollItem>;

/// <summary>R2-FIX-1 (A-5): an active account the posting step can pay a fund's net from. <see cref="Available"/> =
/// <see cref="Balance"/> less the outflow of the account's pending documents (what the post re-checks).</summary>
public sealed record PayrollAccountOption(Guid Id, string NameAr, string Type, decimal Balance, decimal Available);

/// <summary>R2-FIX-1 (A-5): one fund of the sheet's lines (in the caller's scope), its net and its active accounts.</summary>
public sealed record PayrollFundAccounts(Guid FundId, string FundNameAr, decimal Net, IReadOnlyList<PayrollAccountOption> Accounts);

/// <summary><c>GET /api/finance/payroll/{id}/accounts</c> (Payroll.Post) - no <c>Accounts.View</c> needed.</summary>
public sealed record GetPayrollAccountsQuery(Guid Id) : IQuery<IReadOnlyList<PayrollFundAccounts>>;
