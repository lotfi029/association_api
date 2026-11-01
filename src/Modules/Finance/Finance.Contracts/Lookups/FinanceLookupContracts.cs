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
/// <summary>FC A1: <see cref="IsSuspended"/> = the family is «موقوفة» - still allowed, the picker shows a warning.</summary>
public sealed record FinanceFamilyLookupItem(Guid Id, string Number, string FullNameAr, bool IsActive, bool IsSuspended = false);

/// <summary>F6: the kitchen picker on a Kitchen-fund document. Same ids/search split as the beneficiary picker.</summary>
public sealed record FinanceKitchenLookupItem(Guid Id, string NameAr, bool IsActive);

/// <summary>F6: the season picker on a Kitchen-fund document - every status (a historic season is a valid dimension).</summary>
public sealed record FinanceSeasonLookupItem(Guid Id, string Code, string NameAr, Guid KitchenId, string Status);

public sealed record GetFinanceFamilyLookupQuery(string? Search, IReadOnlyList<Guid>? Ids, int Take) : IQuery<IReadOnlyList<FinanceFamilyLookupItem>>;

/// <summary>FAM-A6 (A6-3): a family member for the sponsorship form's «الفرد المكفول» select - the minimum it needs. No
/// national id, gender, age or health data.</summary>
public sealed record FinanceBeneficiaryLookupItem(Guid Id, string Number, string FullNameAr, string RelationAr, bool IsOrphan);

/// <summary>FAM-A6: the ACTIVE members of <paramref name="FamilyId"/>, orphans first, then by number. An unknown family is
/// 404 <c>Finance.BeneficiaryNotFound</c>; an inactive (or merged) family gives an empty list.</summary>
public sealed record GetFinanceBeneficiariesLookupQuery(Guid FamilyId) : IQuery<IReadOnlyList<FinanceBeneficiaryLookupItem>>;

public sealed record GetFinanceKitchenLookupQuery(string? Search, IReadOnlyList<Guid>? Ids, int Take) : IQuery<IReadOnlyList<FinanceKitchenLookupItem>>;

public sealed record GetFinanceSeasonLookupQuery(Guid? KitchenId, string? Search, IReadOnlyList<Guid>? Ids, int Take) : IQuery<IReadOnlyList<FinanceSeasonLookupItem>>;
