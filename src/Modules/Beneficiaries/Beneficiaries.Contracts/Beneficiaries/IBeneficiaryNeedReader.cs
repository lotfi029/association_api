namespace Beneficiaries.Contracts;

/// <summary>
/// split-sup-ben Phase 4, plan §2. A read-only, batch-shaped view of needs for Inventory's own
/// FEFO/entitlement/reporting code, which stays in Inventory (D-SPL-10: the entitlement
/// calculation is Inventory's own domain logic; Beneficiaries owns only the need's data).
/// Implemented <c>internal</c> in <c>Beneficiaries.Infrastructure</c>, queried <c>AsNoTracking</c>.
/// <see cref="NeedSnapshot.Frequency"/>/<see cref="NeedSnapshot.Status"/> are strings, matching how
/// <c>NeedSummary</c> already carries them - Inventory keeps its own internal
/// <c>NeedFrequency</c>/<c>NeedStatus</c> enum copies (unaffected by this move, still used by
/// <c>NeedDueEvaluator</c>'s own signature) and parses these strings with
/// <c>EnumInput.TryParseDefined</c>; a parse failure means the contract has drifted, so it throws
/// <see cref="InvalidOperationException"/> - it is not a user error.
/// </summary>
public interface IBeneficiaryNeedReader
{
    Task<IReadOnlyList<NeedSnapshot>> GetAsync(IReadOnlyCollection<Guid> needIds, CancellationToken ct = default);

    /// <summary>Every currently-Active need, unfiltered and unpaged - the needs-fulfilment report
    /// and the dashboard both evaluate every candidate in memory afterward (C6: neither actually
    /// needs server-side paging, since <c>NeedDueEvaluator</c> must run per-need regardless before
    /// either caller can decide which rows are due). <c>GetActivePageAsync</c> was considered and
    /// dropped (C6) - nothing in this codebase calls a paged, active-only need query.</summary>
    Task<IReadOnlyList<NeedSnapshot>> GetActiveAllAsync(CancellationToken ct = default);

    /// <summary>RV3 (INV-F4): one beneficiary's Active needs for the given products - so a distribution line
    /// added without a <c>NeedId</c> is attached to its need at confirm, and the entitlement guard applies.</summary>
    Task<IReadOnlyList<NeedSnapshot>> GetActiveForBeneficiaryAsync(Guid beneficiaryId, IReadOnlyCollection<Guid> productIds, CancellationToken ct = default);
}

public sealed record NeedSnapshot(
    Guid Id, Guid BeneficiaryId, Guid ProductId, decimal RequiredQuantity, string Frequency,
    DateOnly StartDate, DateOnly? EndDate, string Status);
