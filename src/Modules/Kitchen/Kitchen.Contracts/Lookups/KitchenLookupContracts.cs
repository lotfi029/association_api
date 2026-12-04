using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Lookups;

/// <summary>B1 (G1). <see cref="IsActive"/> IS included, unlike Inventory's own
/// <c>Inventory.Contracts.ProductRef</c>-derived pickers elsewhere in this port - ids-mode must be
/// able to signal a deactivated product back to the caller (a recipe/request/stock row referencing
/// one).</summary>
/// <summary>KW2: <see cref="StockUomId"/> and <see cref="IsTemplate"/> appended (a recipe ingredient's unit picker; a template is never stocked).</summary>
public sealed record ProductLookupItem(Guid Id, string Sku, string NameAr, string UnitNameAr, bool AllowsFractions, bool IsActive, Guid? StockUomId = null, bool IsTemplate = false);

/// <summary>A fund a production line or a line purchase order can pick (PNK), read through Finance's fund directory.</summary>
public sealed record FundLookupItem(Guid Id, string Code, string NameAr, bool IsActive);

public sealed record WarehouseLookupItem(Guid Id, string Code, string NameAr, bool IsActive, Guid? FundId = null);

/// <summary>FC A1: <see cref="IsSuspended"/> = the family is «موقوفة» (allowed, with a warning).</summary>
public sealed record BeneficiaryLookupItem(Guid Id, string Number, string FullNameAr, bool IsActive, bool IsSuspended = false);

/// <summary>
/// Dual mode: when <see cref="Ids"/> is non-empty, resolves those exact products (active AND
/// inactive - an existing recipe/request/stock row must still show a deactivated product's name).
/// When <see cref="Ids"/> is empty/null, falls back to <see cref="Search"/> against ACTIVE products
/// only (an inactive product should never be offered as a new pick). <paramref name="Take"/> is
/// clamped to [1, 50] (default 20 when &lt;= 0). Capped at 200 ids by
/// <see cref="GetProductLookupValidator"/> when <see cref="Ids"/> is used.
/// </summary>
public sealed record GetProductLookupQuery(string? Search, IReadOnlyCollection<Guid>? Ids, int Take) : IQuery<IReadOnlyList<ProductLookupItem>>;

/// <summary>The whole warehouse catalogue, unfiltered (both active and
/// inactive; the client greys out inactive rows using <see cref="WarehouseLookupItem.IsActive"/>).</summary>
public sealed record GetWarehouseLookupQuery(string? Kind = null) : IQuery<IReadOnlyList<WarehouseLookupItem>>;

/// <summary>
/// Dual mode, mirroring <see cref="GetProductLookupQuery"/>'s own ids-vs-search split: when
/// <see cref="Ids"/> is non-empty, resolves those exact beneficiaries (active AND inactive - an
/// existing distribution row must still show an inactive beneficiary's name). When
/// <see cref="Ids"/> is empty/null, falls back to <see cref="Search"/> against ACTIVE beneficiaries
/// only - an inactive beneficiary is refused at meal-distribution confirm with a 409, so search must
/// not offer one as a new pick. Capped at 200 ids by <see cref="GetBeneficiaryLookupValidator"/>
/// when <see cref="Ids"/> is used.
/// </summary>
public sealed record GetBeneficiaryLookupQuery(string? Search, IReadOnlyCollection<Guid>? Ids, int Take) : IQuery<IReadOnlyList<BeneficiaryLookupItem>>;
