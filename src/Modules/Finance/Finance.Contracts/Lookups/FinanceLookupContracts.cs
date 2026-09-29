using BuildingBlocks.Messaging;

namespace Finance.Contracts.Lookups;

/// <summary>An in-scope, active account for a picker.</summary>
public sealed record AccountLookupItem(Guid Id, string Number, string NameAr, string Type, Guid FundId, string FundNameAr, string FundKind, decimal Balance);

/// <summary>An active category usable on the given fund (its <c>AppliesTo</c> is AnyFund or the fund's kind).</summary>
public sealed record CategoryLookupItem(Guid Id, string Code, string NameAr, string Direction, string AppliesTo, Guid? ParentId);

public sealed record GetAccountLookupQuery(Guid? FundId, string? Type, string? Search) : IQuery<IReadOnlyList<AccountLookupItem>>;

public sealed record GetCategoryLookupQuery(string? Direction, Guid? FundId) : IQuery<IReadOnlyList<CategoryLookupItem>>;

/// <summary>F6: the beneficiary picker (a payee on an expense, a sponsorship's beneficiary). Ids-mode resolves active and
/// inactive (an existing document still shows the name); search-mode returns active only.</summary>
public sealed record FinanceBeneficiaryLookupItem(Guid Id, string Number, string FullNameAr, bool IsActive);

/// <summary>F6: the kitchen picker on a Kitchen-fund document. Same ids/search split as the beneficiary picker.</summary>
public sealed record FinanceKitchenLookupItem(Guid Id, string NameAr, bool IsActive);

/// <summary>F6: the season picker on a Kitchen-fund document - every status (a historic season is a valid dimension).</summary>
public sealed record FinanceSeasonLookupItem(Guid Id, string Code, string NameAr, Guid KitchenId, string Status);

public sealed record GetFinanceBeneficiaryLookupQuery(string? Search, IReadOnlyList<Guid>? Ids, int Take) : IQuery<IReadOnlyList<FinanceBeneficiaryLookupItem>>;

public sealed record GetFinanceKitchenLookupQuery(string? Search, IReadOnlyList<Guid>? Ids, int Take) : IQuery<IReadOnlyList<FinanceKitchenLookupItem>>;

public sealed record GetFinanceSeasonLookupQuery(Guid? KitchenId, string? Search, IReadOnlyList<Guid>? Ids, int Take) : IQuery<IReadOnlyList<FinanceSeasonLookupItem>>;
