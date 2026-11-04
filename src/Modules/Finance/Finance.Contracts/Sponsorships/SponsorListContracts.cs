using BuildingBlocks.Messaging;

namespace Finance.Contracts.Sponsorships;

/// <summary>
/// RD2 (redesign v2, M2): one row of «الكفلاء والمتبرعون» - every non-Vendor supplier (active and inactive). The money
/// fields are null when the caller has no <c>Finance.Sponsorships.View</c> (decided on the server); otherwise they are the
/// fund-scoped figures of <c>SponsorDueBuilder</c> (the dashboard's and R-S2's definitions), zero for a sponsor with no
/// in-scope sponsorship. <see cref="SponsorsKitchen"/> is null without a Kitchen view permission.
/// </summary>
public sealed record SponsorListItem(
    Guid Id, string NameAr, string SupplierType, string? Phone, string? Email, string? ContactPerson, bool IsActive, DateTime CreatedAtUtc,
    int? ActiveSponsorships, decimal? MonthlyCommitment, decimal? RequiredThisMonth, decimal? PaidThisMonth, decimal? RemainingThisMonth,
    decimal? LateEarlierMonths, decimal? TotalDue, decimal? Advance, DateOnly? LastPaymentDate, bool? IsLate, bool? SponsorsKitchen,
    string? Address = null, string? TaxNumber = null, string? Notes = null);

/// <summary>RD2: the sponsors list. Comma-list groups (values OR-ed inside a group, AND-ed across): <see cref="Types"/>
/// (the supplier types except Vendor), <see cref="Active"/> (active/inactive), <see cref="Money"/> (late/dueThisMonth/advance -
/// ignored without Sponsorships.View), <see cref="Kitchen"/> (yes - ignored without a Kitchen view permission).
/// <see cref="Search"/>: name, phone or contact person. Sorted by total due (then name) with money, by name without.
/// 0-based optional paging (RV6).</summary>
public sealed record GetSponsorsQuery(
    string? Search, IReadOnlyList<string>? Types, IReadOnlyList<string>? Active, IReadOnlyList<string>? Money,
    IReadOnlyList<string>? Kitchen, Guid? FundId, int? Page, int? PageSize) : IQuery<IReadOnlyList<SponsorListItem>>;

/// <summary>RD2: the facet counts beside the sponsors list - the same filter function, each group without its own filter.
/// Groups: <c>supplierType</c>, <c>active</c>, <c>money</c> (absent without Sponsorships.View), <c>kitchen</c> (absent without
/// a Kitchen view permission).</summary>
public sealed record GetSponsorFacetsQuery(GetSponsorsQuery Filter) : IQuery<SponsorFacets>;

public sealed record SponsorFacets(int Total, IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Facets);

/// <summary>RD2 (P6): a sponsor's «المستحقات» - every Open installment of its owed sponsorships (in scope) due on or before
/// the end of next month, oldest first; <see cref="SponsorDueItem.IsOverdue"/> is THE late rule with the sponsor's grace.</summary>
public sealed record GetSponsorDuesQuery(Guid SupplierId) : IQuery<SponsorDues>;

public sealed record SponsorDues(int GraceDays, DateOnly Until, IReadOnlyList<SponsorDueItem> Items);

public sealed record SponsorDueItem(
    Guid SponsorshipId, string SponsorshipNumber, Guid FamilyId, string FamilyNameAr, string FamilyNumber, SponsorshipMemberRef? Member,
    Guid InstallmentId, DateOnly PeriodStart, DateOnly PeriodEnd, DateOnly DueDate, decimal ExpectedAmount, decimal PaidAmount,
    decimal Remaining, bool IsOverdue);
