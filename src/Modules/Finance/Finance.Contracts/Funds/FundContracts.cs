using BuildingBlocks.Messaging;

namespace Finance.Contracts.Funds;

/// <summary>A fund with its balance: the sum of its own movements, split into cash and bank by the type of the account each one
/// is on. One of the two may be below zero while the total is not. <c>AccountCount</c>: the accounts its money is on.
/// <para><c>WaitingIn</c> / <c>WaitingOut</c>: what its documents that still wait to post (Draft, PendingApproval) would bring in
/// and take out; a transfer between two funds waits out on one and in on the other. <c>WaitingCount</c> counts them all, also a
/// transfer inside the fund and a document with no amount yet, which move nothing.</para>
/// <para><c>AllowNegative</c>: «يسمح بالسالب». <c>ServesModule</c>: Inventory, Kitchen, Needs, Sponsorships, Loans or null.</para>
/// <para><c>ParentFundId</c>: a program's pocket is inside the fund that serves the sponsorships. Every figure here is the fund's own;
/// <c>Pockets</c> adds up those inside it, null when it has none. The fund's total is the two together.</para></summary>
public sealed record FundSummary(
    Guid Id, string Code, string NameAr, string Kind, bool IsSystem, bool IsActive, string? Notes,
    decimal Balance, decimal CashBalance, decimal BankBalance, int AccountCount,
    decimal WaitingIn = 0, decimal WaitingOut = 0, int WaitingCount = 0,
    bool AllowNegative = false, string? ServesModule = null, Guid? ParentFundId = null,
    FundPocketsSum? Pockets = null);

/// <summary>The pockets inside a fund: <c>Count</c> are the open ones; the figures are of all of them.</summary>
public sealed record FundPocketsSum(
    int Count, decimal Balance, decimal CashBalance, decimal BankBalance, decimal WaitingIn, decimal WaitingOut, int WaitingCount);

/// <summary>One document of a fund (<c>GET /funds/{id}/documents</c>). <c>Effect</c>: what the document did to THIS fund, the sum of
/// the fund's own movements of it - minus on the giving side of a transfer between funds and plus on the other, 0 for a transfer
/// inside the fund; null while it is not posted. A transfer's <c>AccountNameAr</c> is the account it takes from. <c>Source</c>: as on
/// <c>TransactionSummary</c>; a reversal's is its original's.
/// <c>OtherFundNameAr</c>: the other fund of a transfer between funds, null when the caller may not see it.
/// <c>PocketNameAr</c>: the program's pocket the document is on; null when it is on the fund asked for.</summary>
public sealed record FundDocumentRow(
    Guid Id, string Number, string Type, string Status, DateOnly Date, decimal Amount, decimal? Effect,
    string? AccountNameAr, string? ToAccountNameAr, string? CategoryNameAr, string? CounterpartyAr, string? Notes,
    string Source, bool NeedsReview, string? OtherFundNameAr, string? PocketNameAr = null);

public sealed record FundAccessItem(Guid EmployeeId, string EmployeeNumber, string FullNameAr, bool IsActive, Guid GrantedBy, DateTime GrantedAtUtc);

public sealed record GetFundsQuery(bool IncludeInactive) : IQuery<IReadOnlyList<FundSummary>>;

public sealed record GetFundQuery(Guid Id) : IQuery<FundSummary>;

/// <summary>Every document whose money belongs to the fund or to a pocket inside it (either side of a transfer), in any status, newest first. Optional
/// 0-based paging: no <see cref="Page"/> = the whole list. <see cref="From"/>/<see cref="To"/> bound the document date, inclusive.
/// <see cref="Search"/> finds what the documents list's search finds.</summary>
public sealed record GetFundDocumentsQuery(Guid FundId, DateOnly? From, DateOnly? To, string? Search, int? Page, int? PageSize)
    : IQuery<IReadOnlyList<FundDocumentRow>>;

/// <summary><see cref="AllowNegative"/> also needs Finance.Funds.AllowNegative (403 <c>Finance.AllowNegativeRequired</c>).</summary>
public sealed record CreateFundCommand(string Code, string NameAr, string? Notes, string? ServesModule = null, bool AllowNegative = false) : ICommand<Guid>;

public sealed record UpdateFundCommand(Guid Id, string NameAr, string? Notes) : ICommand;

/// <summary><see cref="ConfirmWaiting"/>: the caller was told that documents wait on the fund and stops it all the same.</summary>
public sealed record SetFundActiveCommand(Guid Id, bool IsActive, bool ConfirmWaiting = false) : ICommand;

public sealed record SetFundAllowNegativeCommand(Guid Id, bool AllowNegative) : ICommand;

/// <summary><see cref="Module"/>: Inventory, Kitchen, Needs, Sponsorships, Loans, or null for none. One active fund at most serves a
/// module (409 <c>Finance.FundModuleTaken</c>).</summary>
public sealed record SetFundModuleCommand(Guid Id, string? Module) : ICommand;

/// <summary>One change of a fund. <c>Field</c>: Created, NameAr, IsActive, AllowNegative or ServesModule; <c>From</c> / <c>To</c> as text
/// (true / false, a module's name, or null).</summary>
public sealed record FundChange(DateTime AtUtc, string Field, string? From, string? To, Guid? ByEmployeeId, string? ByNameAr);

/// <summary>The fund's changes, newest first.</summary>
public sealed record GetFundChangesQuery(Guid FundId) : IQuery<IReadOnlyList<FundChange>>;

public sealed record GetFundAccessQuery(Guid FundId) : IQuery<IReadOnlyList<FundAccessItem>>;

/// <summary>Replaces the fund's access list with <see cref="EmployeeIds"/> (D-FIN-19).</summary>
public sealed record SetFundAccessCommand(Guid FundId, IReadOnlyList<Guid> EmployeeIds) : ICommand;
