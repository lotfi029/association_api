using BuildingBlocks.Messaging;

namespace Finance.Contracts.Accounts;

/// <summary><see cref="Type"/> is <c>Cash</c> or <c>Bank</c>. An account carries money of any fund. <see cref="CheckAfterDays"/> is the setting:
/// how long an account may go without a check.</summary>
public sealed record AccountSummary(
    Guid Id, string Number, string NameAr, string Type, string? BankName, string? AccountNumber,
    decimal Balance, bool IsActive, DateOnly? LastReconciledOn = null, decimal PendingIn = 0, decimal PendingOut = 0,
    bool IsMain = false, int CheckAfterDays = 30);

/// <summary><see cref="HasMovements"/>: the account has a ledger row other than an Opening one (its opening balance and
/// fund are then locked). <see cref="FundId"/>: whose its starting balance was, null outside the caller's funds.
/// <see cref="Funds"/>: whose money is on it now.</summary>
public sealed record AccountDetail(
    Guid Id, string Number, string NameAr, string Type, Guid? FundId, string FundNameAr, string? BankName, string? BankBranch,
    string? AccountNumber, string? Iban, Guid? CustodianEmployeeId, string? CustodianNameAr, decimal OpeningBalance,
    DateOnly OpeningDate, decimal Balance, string? Notes, bool IsActive, bool HasMovements, DateTime CreatedAtUtc,
    DateOnly? LastReconciledOn = null, decimal PendingIn = 0, decimal PendingOut = 0, bool IsMain = false,
    IReadOnlyList<AccountFundPart>? Funds = null);

/// <summary>One fund's money on an account; <see cref="FundId"/> null = the funds outside the caller's scope, together.</summary>
public sealed record AccountFundPart(Guid? FundId, string NameAr, decimal Amount);

/// <summary><see cref="FundId"/>: the accounts this fund has movements on.</summary>
public sealed record GetAccountsQuery(Guid? FundId, string? Type, bool ActiveOnly) : IQuery<IReadOnlyList<AccountSummary>>;

public sealed record GetAccountQuery(Guid Id) : IQuery<AccountDetail>;

/// <summary><see cref="FundId"/>: whose money <see cref="OpeningBalance"/> is; needed only with one.</summary>
public sealed record CreateAccountCommand(
    string NameAr, string Type, Guid? FundId, string? BankName, string? BankBranch, string? AccountNumber, string? Iban,
    Guid? CustodianEmployeeId, decimal OpeningBalance, DateOnly OpeningDate, string? Notes) : ICommand<Guid>;

/// <summary>Changing <see cref="FundId"/> (null keeps it) and
/// <see cref="OpeningDate"/> needs an account with no ledger row at all; changing <see cref="OpeningBalance"/> one with no ledger row
/// but its Opening ones (a delta Opening row is posted).</summary>
public sealed record UpdateAccountCommand(
    Guid Id, string NameAr, Guid? FundId, string? BankName, string? BankBranch, string? AccountNumber, string? Iban,
    Guid? CustodianEmployeeId, decimal OpeningBalance, DateOnly OpeningDate, string? Notes) : ICommand;

public sealed record SetAccountActiveCommand(Guid Id, bool IsActive) : ICommand;

/// <summary>«الخزينة الرئيسية» of the association. Marking one takes the mark off the other; false leaves none.</summary>
public sealed record SetMainAccountCommand(Guid Id, bool IsMain) : ICommand;
