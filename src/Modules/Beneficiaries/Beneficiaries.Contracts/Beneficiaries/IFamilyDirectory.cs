namespace Beneficiaries.Contracts;

/// <summary>
/// split-sup-ben Phase 4, plan §2. A read-only, batch-shaped view of beneficiaries for another
/// module's own write-time existence checks and filters (CLAUDE.md's own rule: "every contract
/// that returns one thing also returns many"). Implemented <c>internal</c> in
/// <c>Beneficiaries.Infrastructure</c>, queried <c>AsNoTracking</c>. Used by Inventory's own
/// Distributions and Returns, Kitchen's meal lines and Finance's sponsorships and payees.
/// </summary>
public interface IFamilyDirectory
{
    Task<IReadOnlyList<FamilyRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>BS-A2: the beneficiaries holding <paramref name="caseTypeId"/> among their case types (any match).</summary>
    Task<IReadOnlyList<Guid>> GetIdsByCaseTypeAsync(Guid caseTypeId, CancellationToken ct = default);

    /// <summary>
    /// B1 (G1) - free-text search (matches <see cref="FamilyRef.Number"/> or
    /// <see cref="FamilyRef.FullNameAr"/>) for Kitchen's own meal-distribution beneficiary
    /// picker. <paramref name="activeOnly"/> is the only place this method filters on
    /// <see cref="FamilyRef.IsActive"/> - search always passes <c>true</c>, since an inactive
    /// beneficiary is refused at meal-distribution confirm with a 409, so offering one in search
    /// would just produce an error later. Ids-mode callers use <see cref="GetAsync"/> instead, which
    /// never filters, so an inactive beneficiary's name still resolves on an existing distribution
    /// row.
    /// </summary>
    Task<IReadOnlyList<FamilyRef>> SearchAsync(string? search, int take, bool activeOnly, CancellationToken ct = default);

    /// <summary>FAM-A2 (plan §6): members by id, any status - Finance validates a sponsorship's <c>BeneficiaryId</c> (it must be
    /// in the sponsorship's family and active) and shows the member's name. Never filtered; no health data.</summary>
    Task<IReadOnlyList<BeneficiaryRef>> GetBeneficiariesByIdAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>FAM-A6: one family's members for Finance's sponsorship form. <paramref name="activeOnly"/> = <c>Status ==
    /// Active</c>. No health data. Org-wide (the caller gates the route).</summary>
    Task<IReadOnlyList<BeneficiaryRef>> GetBeneficiariesAsync(Guid familyId, bool activeOnly, CancellationToken ct = default);

    /// <summary>FAM-A4 (FAM-A0 R3): the family <paramref name="familyId"/> lives on as - itself, or the end of its
    /// <c>MergedIntoId</c> chain. Finance's move handler retargets to this, so a move processed after the target was merged
    /// still lands on the surviving family, never on an inactive merged one.</summary>
    Task<Guid> ResolveSurvivingFamilyAsync(Guid familyId, CancellationToken ct = default);

    /// <summary><see cref="ResolveSurvivingFamilyAsync"/> for many families in one query: every id asked for is a key.</summary>
    Task<IReadOnlyDictionary<Guid, Guid>> ResolveSurvivingFamiliesAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default);

    /// <summary>The surviving family of <paramref name="familyId"/> first, then every family merged into it (their finished
    /// records stay on them). Empty when the family doesn't exist.</summary>
    Task<IReadOnlyList<Guid>> GetHouseholdIdsAsync(Guid familyId, CancellationToken ct = default);

    /// <summary>SE-2: each family's priority (name, rank, colour), read live - a family with none is left out. One query.</summary>
    Task<IReadOnlyDictionary<Guid, PriorityRef>> GetPrioritiesAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default);

    /// <summary>PTY P5: every family (any status) as a lean row, for Finance's party accounts list - a family with no party
    /// account still shows (at zero). One query; no members, no health data. Org-wide (the caller gates the route).</summary>
    Task<IReadOnlyList<FamilyListRef>> ListAllAsync(CancellationToken ct = default);

    /// <summary>The ids of the families (any status) whose own name contains <paramref name="search"/>, for another module's list
    /// search. Unlike <see cref="SearchAsync"/> it never looks at a member, a phone or a national id: the caller's rows show the
    /// family's name only, so a match on anything else would tell more than they do. At most <paramref name="take"/>: a caller asks
    /// for one more than it accepts, so a cut answer is never mistaken for a whole one. An empty text gives no id.</summary>
    Task<IReadOnlyList<Guid>> SearchIdsByNameAsync(string? search, int take, CancellationToken ct = default);
}

/// <summary>PTY P5: a family as the party accounts list shows it.</summary>
public sealed record FamilyListRef(Guid Id, string Number, string FullNameAr, bool IsActive);

/// <summary>BS-A2: <see cref="CaseTypeIds"/> replaces the single <c>CaseTypeId</c> (no consumer read it).</summary>
/// <summary>FC A1: <see cref="IsActive"/> is false only for an Inactive family (refused for new links); <see cref="IsSuspended"/>
/// is the pickers' warning flag («موقوفة» - still allowed).</summary>
/// <summary>LR-FIX-1: <see cref="Phone"/> is the household's own phone (the lending dashboard's «اتصل»).</summary>
/// <summary>SE-1: <see cref="PriorityId"/> and <see cref="NetIncome"/> (the stored net monthly income) feed a sponsor
/// program's eligibility check; Finance only compares them, it never shows the income.</summary>
public sealed record FamilyRef(
    Guid Id, string Number, string FullNameAr, bool IsActive, IReadOnlyList<Guid> CaseTypeIds, bool IsSuspended = false, string? Phone = null,
    Guid? PriorityId = null, decimal? NetIncome = null);

/// <summary>FAM-A2: a member as another module sees it. <see cref="FamilyId"/> is the member's CURRENT family (members
/// move - plan §4.4); <see cref="IsActive"/> is the member's own status (Active), not the family's.</summary>
public sealed record BeneficiaryRef(Guid Id, string Number, string FullNameAr, Guid FamilyId, string RelationAr, bool IsActive, bool IsOrphan);
