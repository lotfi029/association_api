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
/// sensitive line when the caller lacks Members.Health. Never copied into events or family events (D15).
/// SE-2: <see cref="IsUrgent"/> is the line's own priority (Urgent) - the program due list puts urgent lines first.</summary>
public sealed record NeedLineRef(
    Guid Id, Guid NeedId, string NeedNumber, Guid FamilyId, Guid? BeneficiaryId, string? CategoryNameAr, string Status, bool IsOneTime,
    bool IsSensitive, bool IsUrgent = false);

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

    /// <summary>SE-2: a family's open lines (Open, Waiting, InProgress), newest need first. Sensitive lines only with
    /// <paramref name="includeSensitive"/> (left out otherwise, never named).</summary>
    Task<IReadOnlyList<NeedLineRef>> GetOpenForFamilyAsync(Guid familyId, bool includeSensitive, CancellationToken ct = default);
}

/// <summary>RVF (H5): one module's documents that point at a need line. <see cref="Numbers"/> = every status (a delete is
/// refused while any exists - no FK crosses the schemas); <see cref="LiveNumbers"/> = the ones still running (a sponsorship
/// Draft/Active/Suspended, a lending Draft/Active/PartiallyReturned) - the line can't be closed while any exists.</summary>
public sealed record NeedLineUsage(string ModuleAr, string KindAr, IReadOnlyList<string> Numbers, IReadOnlyList<string> LiveNumbers);

/// <summary>RVF (H5): implemented by every module that stores a need line id (Finance sponsorships, Inventory lendings).
/// Org-wide, numbers only. <b>A new column holding a need line id needs a probe</b>, or deleting the line strands it.</summary>
public interface INeedLineUsageProbe
{
    Task<NeedLineUsage> GetAsync(Guid lineId, CancellationToken ct = default);
}
