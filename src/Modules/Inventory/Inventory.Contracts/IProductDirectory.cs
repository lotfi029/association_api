namespace Inventory.Contracts;

/// <summary>
/// split-sup-ben Phase 3, plan §2. A read-only, batch-shaped view of products for another
/// module's own write-time existence checks (CLAUDE.md's own rule: "every contract that returns
/// one thing also returns many"). Implemented <c>internal</c> in <c>Inventory.Infrastructure</c>,
/// queried <c>AsNoTracking</c>. Used by Suppliers (<c>LinkSupplierProductHandler</c>) and Kitchen
/// (BS-A1: Beneficiaries' need handler, its other first consumer, is gone).
/// </summary>
public interface IProductDirectory
{
    Task<IReadOnlyList<ProductRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>
    /// B1 (G1) - free-text search (matches <see cref="ProductRef.Sku"/> or
    /// <see cref="ProductRef.NameAr"/>) for Kitchen's own reference picker, so a Cook (who holds no
    /// <c>Inventory.Products.*</c> permission) can still resolve product names. <paramref
    /// name="activeOnly"/> is the only place this method filters on <see cref="ProductRef.IsActive"/> -
    /// search always passes <c>true</c> (an inactive product should not be offered as a new pick),
    /// while ids-mode callers use <see cref="GetAsync"/> instead, which never filters, so a
    /// deactivated product's name still resolves on an existing recipe/request/stock row.
    /// </summary>
    Task<IReadOnlyList<ProductRef>> SearchAsync(string? search, int take, bool activeOnly, CancellationToken ct = default);
}

/// <summary>Kitchen (K0) added <see cref="UnitOfMeasureId"/>, <see cref="UnitNameAr"/> and
/// <see cref="AllowsFractions"/> - a recipe ingredient's <c>QuantityPerYield</c> and every request/
/// write-off quantity must respect the product's own unit rule, the same check
/// the stock entry line rules (<c>QuantityRules</c>) make against a direct
/// <c>Inventory.Domain.Lookups.UnitOfMeasure</c> read (a read Kitchen cannot make itself, since
/// only <c>Inventory.Contracts</c> types are public).</summary>
/// <para>UOM: these are the product's DEFAULT unit - the one unit the Kitchen works in. A product with no default unit
/// has <see cref="HasUnit"/> false (and an empty id, an empty name, no fractions); a Kitchen write refuses it with
/// <c>Item.DefaultUnitMissing</c>.</para>
public sealed record ProductRef(
    Guid Id, string Sku, string NameAr, bool IsActive,
    Guid UnitOfMeasureId, string UnitNameAr, bool AllowsFractions, bool HasUnit = true,
    bool IsTemplate = false, Guid? VariantOfId = null, Guid? StockUomId = null, bool IsLendable = false);
