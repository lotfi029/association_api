namespace Inventory.Contracts;

/// <summary>
/// split-sup-ben Phase 3, plan §2. A read-only, batch-shaped view of products for another
/// module's own write-time existence checks (CLAUDE.md's own rule: "every contract that returns
/// one thing also returns many"). Implemented <c>internal</c> in <c>Inventory.Infrastructure</c>,
/// queried <c>AsNoTracking</c>. Used by Suppliers (<c>LinkSupplierProductHandler</c>) and, from
/// Phase 4, Beneficiaries (<c>CreateNeedHandler</c>).
/// </summary>
public interface IProductDirectory
{
    Task<IReadOnlyList<ProductRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);
}

/// <summary>Kitchen (K0) added <see cref="UnitOfMeasureId"/>, <see cref="UnitNameAr"/> and
/// <see cref="AllowsFractions"/> - a recipe ingredient's <c>QuantityPerYield</c> and every request/
/// write-off quantity must respect the product's own unit rule, the same check
/// <c>AddDistributionItemHandler</c> already makes inline against a direct
/// <c>Inventory.Domain.Lookups.UnitOfMeasure</c> read (a read Kitchen cannot make itself, since
/// only <c>Inventory.Contracts</c> types are public).</summary>
public sealed record ProductRef(
    Guid Id, string Sku, string NameAr, string? NameEn, bool IsActive,
    Guid UnitOfMeasureId, string UnitNameAr, bool AllowsFractions);
