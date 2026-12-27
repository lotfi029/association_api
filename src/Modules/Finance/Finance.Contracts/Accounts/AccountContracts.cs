using BuildingBlocks.Messaging;

namespace Finance.Contracts.Accounts;

/// <summary><see cref="Type"/> is <c>Cash</c> or <c>Bank</c>.</summary>
public sealed record AccountSummary(
    Guid Id, string Number, string NameAr, string Type, Guid FundId, string FundNameAr, string? BankName, string? AccountNumber,
    decimal Balance, bool IsActive, DateOnly? LastReconciledOn = null, decimal PendingIn = 0, decimal PendingOut = 0,
    bool IsMain = false);

/// <summary><see cref="HasMovements"/>: the account has a ledger row other than an Opening one (its opening balance and
/// fund are then locked).</summary>
public sealed record AccountDetail(
    Guid Id, string Number, string NameAr, string Type, Guid FundId, string FundNameAr, string? BankName, string? BankBranch,
    string? AccountNumber, string? Iban, Guid? CustodianEmployeeId, string? CustodianNameAr, decimal OpeningBalance,
    DateOnly OpeningDate, decimal Balance, string? Notes, bool IsActive, bool HasMovements, DateTime CreatedAtUtc,
    DateOnly? LastReconciledOn = null, decimal PendingIn = 0, decimal PendingOut = 0, bool IsMain = false);

public sealed record GetAccountsQuery(Guid? FundId, string? Type, bool ActiveOnly) : IQuery<IReadOnlyList<AccountSummary>>;

public sealed record GetAccountQuery(Guid Id) : IQuery<AccountDetail>;

public sealed record CreateAccountCommand(
    string NameAr, string Type, Guid FundId, string? BankName, string? BankBranch, string? AccountNumber, string? Iban,
    Guid? CustodianEmployeeId, decimal OpeningBalance, DateOnly OpeningDate, string? Notes) : ICommand<Guid>;

/// <summary>Changing <see cref="FundId"/> needs an account nothing references yet; changing <see cref="OpeningBalance"/>
/// needs an account with no ledger row but its Opening ones (a delta Opening row is posted); changing
/// <see cref="OpeningDate"/> needs an account with no ledger row at all.</summary>
public sealed record UpdateAccountCommand(
    Guid Id, string NameAr, Guid FundId, string? BankName, string? BankBranch, string? AccountNumber, string? Iban,
    Guid? CustodianEmployeeId, decimal OpeningBalance, DateOnly OpeningDate, string? Notes) : ICommand;

public sealed record SetAccountActiveCommand(Guid Id, bool IsActive) : ICommand;

/// <summary>«الخزينة الرئيسية» of the account's fund. Marking one takes the mark off the fund's other box; false leaves the fund
/// with none.</summary>
public sealed record SetMainAccountCommand(Guid Id, bool IsMain) : ICommand;
