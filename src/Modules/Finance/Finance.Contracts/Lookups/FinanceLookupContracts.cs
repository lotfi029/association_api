using BuildingBlocks.Messaging;

namespace Finance.Contracts.Lookups;

/// <summary>An in-scope, active account for a picker.</summary>
public sealed record AccountLookupItem(Guid Id, string Number, string NameAr, string Type, Guid FundId, string FundNameAr, string FundKind, decimal Balance);

/// <summary>An active category usable on the given fund (its <c>AppliesTo</c> is AnyFund or the fund's kind).</summary>
public sealed record CategoryLookupItem(Guid Id, string Code, string NameAr, string Direction, string AppliesTo, Guid? ParentId);

public sealed record GetAccountLookupQuery(Guid? FundId, string? Type, string? Search) : IQuery<IReadOnlyList<AccountLookupItem>>;

public sealed record GetCategoryLookupQuery(string? Direction, Guid? FundId) : IQuery<IReadOnlyList<CategoryLookupItem>>;
