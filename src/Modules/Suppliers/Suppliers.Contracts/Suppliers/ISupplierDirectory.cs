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
}

public sealed record SupplierRef(Guid Id, string NameAr, string? NameEn, string SupplierType, bool IsActive);
