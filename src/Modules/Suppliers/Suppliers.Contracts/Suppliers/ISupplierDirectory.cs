namespace Suppliers.Contracts;

/// <summary>
/// split-sup-ben Phase 3, plan §2. A read-only, batch-shaped view of suppliers for another
/// module's own write-time existence checks and filters - never a full <see cref="Guid"/>-by-
/// <see cref="Guid"/> lookup loop (CLAUDE.md's own rule: "every contract that returns one thing
/// also returns many"). Implemented <c>internal</c> in <c>Suppliers.Infrastructure</c>, queried
/// <c>AsNoTracking</c>. Used by Inventory's own Receipts, Returns, and the supplier-history report.
/// </summary>
public interface ISupplierDirectory
{
    Task<IReadOnlyList<SupplierRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>Returns every supplier id whose type code matches (case-insensitive), or an empty list for an unknown
    /// code. PNK D13: Donor = the Sponsorship rule's types, Vendor = the purchase order rule's.</summary>
    Task<IReadOnlyList<Guid>> GetIdsByTypeAsync(string supplierType, CancellationToken ct = default);

    /// <summary>BS-A9: name, phone and email for a batch of suppliers, in one call (the sponsorship dashboard and its
    /// reports show a sponsor's contact; no GUID is shown without a name). A separate method, so <see cref="SupplierRef"/>'s
    /// other users are unchanged. Inactive suppliers are returned too (a sponsor's history keeps its name).</summary>
    Task<IReadOnlyList<SupplierContactRef>> GetContactsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>RD2 (redesign v2, M2): every sponsor - every supplier whose type the Sponsorship rule allows (PNK D13), active and inactive,
    /// with its contact fields and registration date, in one call (the «الكفلاء والمتبرعون» list; a few hundred rows).</summary>
    Task<IReadOnlyList<SupplierDonorRef>> ListDonorsAsync(CancellationToken ct = default);

    /// <summary>PNK D13: the type ids a rule (<see cref="SupplierFeatures"/>) allows; empty for an unknown feature.</summary>
    Task<IReadOnlyList<Guid>> GetAllowedTypeIdsAsync(string feature, CancellationToken ct = default);

    /// <summary>The ids of the suppliers (any type, active or not) whose name contains <paramref name="search"/>, for another
    /// module's list search. The name only, never the phone or email. At most <paramref name="take"/>: a caller asks for one more
    /// than it accepts, so a cut answer is never mistaken for a whole one. An empty text gives no id.</summary>
    Task<IReadOnlyList<Guid>> SearchIdsByNameAsync(string? search, int take, CancellationToken ct = default);
}

/// <summary>PNK D13: <see cref="SupplierType"/> is the type's code; <see cref="AllowedFor"/> lists the
/// <see cref="SupplierFeatures"/> whose rules allow the type - a consumer checks <c>Allows(feature)</c>.</summary>
public sealed record SupplierRef(Guid Id, string NameAr, string SupplierType, bool IsActive, Guid SupplierTypeId = default, IReadOnlyList<string>? AllowedFor = null)
{
    public bool Allows(string feature) => AllowedFor?.Contains(feature) == true;
}

public sealed record SupplierContactRef(Guid Id, string NameAr, string? Phone, string? Email, bool IsActive);

/// <summary>RD2: a sponsor for the sponsors list. PNK D13: a supplier whose type the Sponsorship rule allows.</summary>
public sealed record SupplierDonorRef(
    Guid Id, string NameAr, string SupplierType, string? Phone, string? Email, string? ContactPerson, bool IsActive, DateTime CreatedAtUtc,
    string? Address = null, string? TaxNumber = null, string? Notes = null, Guid? SupplierTypeId = null, string? SupplierTypeNameAr = null);
