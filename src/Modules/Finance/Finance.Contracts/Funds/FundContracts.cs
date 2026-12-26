using BuildingBlocks.Messaging;

namespace Finance.Contracts.Funds;

/// <summary>A fund with its balance: the sum of its own movements, split into cash and bank by the type of the account each one
/// is on. One of the two may be below zero while the total is not. <c>AccountCount</c>: the accounts that belong to it today.</summary>
public sealed record FundSummary(
    Guid Id, string Code, string NameAr, string Kind, bool IsSystem, bool IsActive, string? Notes,
    decimal Balance, decimal CashBalance, decimal BankBalance, int AccountCount);

public sealed record FundAccessItem(Guid EmployeeId, string EmployeeNumber, string FullNameAr, bool IsActive, Guid GrantedBy, DateTime GrantedAtUtc);

public sealed record GetFundsQuery(bool IncludeInactive) : IQuery<IReadOnlyList<FundSummary>>;

public sealed record GetFundQuery(Guid Id) : IQuery<FundSummary>;

public sealed record CreateFundCommand(string Code, string NameAr, string? Notes) : ICommand<Guid>;

public sealed record UpdateFundCommand(Guid Id, string NameAr, string? Notes) : ICommand;

public sealed record SetFundActiveCommand(Guid Id, bool IsActive) : ICommand;

public sealed record GetFundAccessQuery(Guid FundId) : IQuery<IReadOnlyList<FundAccessItem>>;

/// <summary>Replaces the fund's access list with <see cref="EmployeeIds"/> (D-FIN-19).</summary>
public sealed record SetFundAccessCommand(Guid FundId, IReadOnlyList<Guid> EmployeeIds) : ICommand;
