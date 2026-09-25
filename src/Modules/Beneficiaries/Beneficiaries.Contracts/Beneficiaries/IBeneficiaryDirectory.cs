namespace Beneficiaries.Contracts;

/// <summary>
/// split-sup-ben Phase 4, plan §2. A read-only, batch-shaped view of beneficiaries for another
/// module's own write-time existence checks and filters (CLAUDE.md's own rule: "every contract
/// that returns one thing also returns many"). Implemented <c>internal</c> in
/// <c>Beneficiaries.Infrastructure</c>, queried <c>AsNoTracking</c>. Used by Inventory's own
/// Distributions, Returns, and the needs-fulfilment report's <c>CaseTypeId</c> filter.
/// </summary>
public interface IBeneficiaryDirectory
{
    Task<IReadOnlyList<BeneficiaryRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    Task<IReadOnlyList<Guid>> GetIdsByCaseTypeAsync(Guid caseTypeId, CancellationToken ct = default);

    /// <summary>
    /// B1 (G1) - free-text search (matches <see cref="BeneficiaryRef.Number"/> or
    /// <see cref="BeneficiaryRef.FullNameAr"/>) for Kitchen's own meal-distribution beneficiary
    /// picker. <paramref name="activeOnly"/> is the only place this method filters on
    /// <see cref="BeneficiaryRef.IsActive"/> - search always passes <c>true</c>, since an inactive
    /// beneficiary is refused at meal-distribution confirm with a 409, so offering one in search
    /// would just produce an error later. Ids-mode callers use <see cref="GetAsync"/> instead, which
    /// never filters, so an inactive beneficiary's name still resolves on an existing distribution
    /// row.
    /// </summary>
    Task<IReadOnlyList<BeneficiaryRef>> SearchAsync(string? search, int take, bool activeOnly, CancellationToken ct = default);
}

public sealed record BeneficiaryRef(Guid Id, string Number, string FullNameAr, string? FullNameEn, Guid CaseTypeId, bool IsActive);
