namespace Beneficiaries.Contracts;

/// <summary>LR (plan §7.1 fallback, D-L1): the answer to "may a lending point at this need line of this household".</summary>
public enum NeedLineCheck
{
    Ok = 0,
    NotFound = 1,
    NotInFamily = 2,
    Closed = 3,

    /// <summary>A sensitive root and the caller lacks Members.Health (D15) - shown to the caller as NotFound.</summary>
    Forbidden = 4,
}

/// <summary>A need line as Inventory sees it (ids, numbers, status). <see cref="CategoryNameAr"/> is withheld (null) for a
/// sensitive line when the caller lacks Members.Health. Never copied into events or family events (D15).</summary>
public sealed record NeedLineRef(
    Guid Id, Guid NeedId, string NeedNumber, Guid FamilyId, Guid? BeneficiaryId, string? CategoryNameAr, string Status, bool IsOneTime,
    bool IsSensitive);

/// <summary>
/// LR (plan §7.1): the minimal need-line read the lending target guard and the need-line links need, because the BEN
/// integration's <c>INeedDirectory</c> does not exist on this branch (DEVIATION). Implemented in Beneficiaries, set-based,
/// AsNoTracking, org-wide; the Health rule is the SPM one (M6/S8).
/// </summary>
public interface INeedLineDirectory
{
    /// <summary>Open, Waiting and InProgress are lendable-against; Fulfilled and Cancelled are Closed.</summary>
    Task<NeedLineCheck> CheckAsync(Guid lineId, Guid familyId, bool includeSensitive, CancellationToken ct = default);

    Task<IReadOnlyList<NeedLineRef>> GetAsync(IReadOnlyCollection<Guid> lineIds, bool includeSensitive, CancellationToken ct = default);
}
