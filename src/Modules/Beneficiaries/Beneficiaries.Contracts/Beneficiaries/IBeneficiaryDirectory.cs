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
}

public sealed record BeneficiaryRef(Guid Id, string Number, string FullNameAr, string? FullNameEn, Guid CaseTypeId, bool IsActive);
