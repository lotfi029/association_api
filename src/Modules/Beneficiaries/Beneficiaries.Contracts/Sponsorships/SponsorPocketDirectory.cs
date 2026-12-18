namespace Beneficiaries.Contracts;

/// <summary>PTY phase 4: a sponsorship a sponsor is (or was) a member of - one of his sponsorship pockets, in the
/// sponsorship's fund.</summary>
public sealed record SponsorPocketRef(Guid SponsorshipId, string Number, string NameAr, Guid FundId, Guid SupplierId);

/// <summary>
/// PTY phase 4: Finance checks a pocket move against the sponsorships a sponsor belongs to (a move never reaches another
/// sponsor's sponsorship, and a sponsorship pocket lives only in its own fund). Declared here by the owner of the data,
/// read by Finance. Org-wide by design (the engine is org-wide); ids, numbers and names only - no amounts.
/// </summary>
public interface ISponsorPocketDirectory
{
    /// <summary>Every sponsorship each supplier is or was a member of (any member status, any sponsorship status).</summary>
    Task<IReadOnlyList<SponsorPocketRef>> GetForSuppliersAsync(IReadOnlyCollection<Guid> supplierIds, CancellationToken ct = default);

    /// <summary>The members of these sponsorships, one row per (sponsorship, member supplier).</summary>
    Task<IReadOnlyList<SponsorPocketRef>> GetAsync(IReadOnlyCollection<Guid> sponsorshipIds, CancellationToken ct = default);
}
