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

    /// <summary>Returns every supplier id whose <c>SupplierType</c> matches, or an empty list if
    /// <paramref name="supplierType"/> does not name a defined member - the identical "undefined
    /// string means no match" shape <c>EnumInput.TryParseDefined</c> already gives every other
    /// enum-string filter in this codebase (INV-FIX-4/M4).</summary>
    Task<IReadOnlyList<Guid>> GetIdsByTypeAsync(string supplierType, CancellationToken ct = default);

    /// <summary>BS-A9: name, phone and email for a batch of suppliers, in one call (the sponsorship dashboard and its
    /// reports show a sponsor's contact; no GUID is shown without a name). A separate method, so <see cref="SupplierRef"/>'s
    /// other users are unchanged. Inactive suppliers are returned too (a sponsor's history keeps its name).</summary>
    Task<IReadOnlyList<SupplierContactRef>> GetContactsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>RD2 (redesign v2, M2): every sponsor - every supplier whose type is not <c>Vendor</c>, active and inactive,
    /// with its contact fields and registration date, in one call (the «الكفلاء والمتبرعون» list; a few hundred rows).</summary>
    Task<IReadOnlyList<SupplierDonorRef>> ListDonorsAsync(CancellationToken ct = default);
}

public sealed record SupplierRef(Guid Id, string NameAr, string SupplierType, bool IsActive);

public sealed record SupplierContactRef(Guid Id, string NameAr, string? Phone, string? Email, bool IsActive);

/// <summary>RD2: a sponsor (a non-Vendor supplier) for the sponsors list.</summary>
public sealed record SupplierDonorRef(
    Guid Id, string NameAr, string SupplierType, string? Phone, string? Email, string? ContactPerson, bool IsActive, DateTime CreatedAtUtc,
    string? Address = null, string? TaxNumber = null, string? Notes = null);
