using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Items;

/// <summary>INV3 P2: Kind is "Plain", "Template" or "Variant". <see cref="VariantCount"/> (association_docs#235) counts every
/// variant of a template, stopped ones too; 0 for the others.</summary>
public sealed record ItemSummary(
    Guid Id, string Code, string NameAr, Guid ItemGroupId, Guid StockUomId, string Kind, Guid? VariantOfId,
    bool IsLendable, int? DefaultLoanDays, string? Description, bool IsActive, int VariantCount = 0);

/// <summary>INV3-UA: <see cref="IsUnit"/> appended (the template's unit attribute, U4). ITEM-ATTR: <see cref="InUse"/>
/// appended - a variant holds a value of it, so it can't be removed from the item.</summary>
public sealed record ItemAttributeRef(Guid AttributeId, string NameAr, int SortOrder, bool IsUnit = false, bool InUse = false);

public sealed record ItemVariantValueRef(Guid AttributeId, string AttributeNameAr, Guid ValueId, string Value, string Code);

public sealed record ItemDetail(
    ItemSummary Item, IReadOnlyList<ItemAttributeRef> TemplateAttributes, IReadOnlyList<ItemVariantValueRef> VariantValues,
    IReadOnlyList<ResolvableUom> Uoms, int VariantCount, bool UomLocked, bool LendableLocked);

/// <summary>A unit a line can use for the item: the factor to the stock unit and where it comes from (Stock, Item,
/// Global, Reverse).</summary>
public sealed record ResolvableUom(Guid UomId, string NameAr, decimal Factor, string Source);

/// <summary><see cref="Kind"/>: Plain, Template, Variant or Stock (Plain + Variant: what a document line can hold).
/// INV3-W AF-2: <see cref="Ids"/> (≤ 200) resolves names - every other filter is ignored and inactive items come back too.
/// association_docs#235, the items page: Kind Main (Plain + Template) is one row per item - a template stands for its variants, so the
/// search finds it by a variant's name or code too (as Kind Template does); <see cref="Active"/> takes only the active or only the stopped ones, whatever
/// <see cref="IncludeInactive"/> says; <see cref="BelowMinimum"/> keeps the items whose own balance, or an active variant's, is under
/// its reorder level in at least one warehouse (needs Stock.View or Reports.View, checked at the endpoint).</summary>
public sealed record GetItemsQuery(
    string? Search, Guid? GroupId, string? Kind, Guid? TemplateId, bool? Lendable, bool IncludeInactive,
    bool IncludeSubgroups = true, int? Page = null, int? PageSize = null, IReadOnlyList<Guid>? Ids = null,
    bool BelowMinimum = false, bool? Active = null) : IQuery<IReadOnlyList<ItemSummary>>;

public sealed record GetItemQuery(Guid Id) : IQuery<ItemDetail>;

/// <summary>ITEM-ATTR: an item is created with its normal data; there is no "template" switch. Attributes given here (or
/// added later, <see cref="AddItemAttributeCommand"/>) make it a template - at most 5, at most one unit attribute (INV3-UA
/// U4). Code empty = generated ITM-00001. INV3-UA (L1): an item can be created lendable.</summary>
public sealed record CreateItemCommand(
    string? Code, string NameAr, Guid ItemGroupId, Guid StockUomId, IReadOnlyList<Guid>? AttributeIds,
    string? Description, bool IsLendable = false, int? DefaultLoanDays = null) : ICommand<Guid>;

/// <summary>ITEM-ATTR: add an attribute to a plain item or a template at any time. A plain item becomes a template; it
/// must hold no stock, no live lending unit and no open document line or purchase order line at that moment.</summary>
public sealed record AddItemAttributeCommand(Guid ItemId, Guid AttributeId) : ICommand;

/// <summary>ITEM-ATTR: remove an attribute no variant uses. A template left with no attribute and no variant is a plain
/// item again.</summary>
public sealed record RemoveItemAttributeCommand(Guid ItemId, Guid AttributeId) : ICommand;

public sealed record UpdateItemCommand(Guid Id, string NameAr, Guid ItemGroupId, Guid StockUomId, string? Description) : ICommand;

public sealed record SetItemActiveCommand(Guid Id, bool IsActive) : ICommand;

/// <summary>D15/D16: locked once the item (or a variant of the template) has ledger rows or units.</summary>
public sealed record SetItemLendableCommand(Guid Id, bool IsLendable, int? DefaultLoanDays) : ICommand;

public sealed record GetItemUomsQuery(Guid ItemId) : IQuery<IReadOnlyList<ResolvableUom>>;

public sealed record AddItemUomCommand(Guid ItemId, Guid UomId, decimal Factor) : ICommand;

public sealed record RemoveItemUomCommand(Guid ItemId, Guid UomId) : ICommand;

/// <summary>INV3-UA (U10): each row's stock unit - the unit value's unit, or the template's.</summary>
public sealed record VariantPreviewRow(
    string Code, string NameAr, string VariantKey, IReadOnlyList<Guid> ValueIds, bool Exists, Guid StockUomId = default,
    string StockUomNameAr = "");

/// <summary>The picked values (any attribute order); every template attribute needs at least one.</summary>
public sealed record PreviewVariantsQuery(Guid TemplateId, IReadOnlyList<Guid> ValueIds) : IQuery<IReadOnlyList<VariantPreviewRow>>;

/// <summary>One combination per entry, each one value per template attribute.</summary>
public sealed record CreateVariantsCommand(Guid TemplateId, IReadOnlyList<IReadOnlyList<Guid>> Combos) : ICommand<IReadOnlyList<Guid>>;

public sealed record ReorderLevelItem(Guid WarehouseId, decimal MinQty);

public sealed record GetReorderLevelsQuery(Guid ItemId) : IQuery<IReadOnlyList<ReorderLevelItem>>;

public sealed record SetReorderLevelCommand(Guid ItemId, Guid WarehouseId, decimal MinQty) : ICommand;

/// <summary>INV3-UA: a unit attribute's value names its unit (U2), appended.</summary>
public sealed record ItemAttributeValueItem(
    Guid Id, string Value, string Code, int SortOrder, bool IsActive, Guid? UomId = null, string? UomNameAr = null);

/// <summary>J: <see cref="Code"/> is server-generated (ATT-0001), appended.</summary>
public sealed record ItemAttributeSummary(
    Guid Id, string NameAr, bool IsActive, IReadOnlyList<ItemAttributeValueItem> Values, string Code, int SortOrder, bool IsUnit = false);

public sealed record GetItemAttributesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<ItemAttributeSummary>>;

public sealed record CreateItemAttributeCommand(string NameAr, int? SortOrder = null, bool IsUnit = false) : ICommand<Guid>;

/// <summary>INV3-UA (U3): <see cref="IsUnit"/> null = unchanged; a change needs an attribute with no values.</summary>
public sealed record UpdateItemAttributeCommand(Guid Id, string NameAr, bool IsActive, int? SortOrder = null, bool? IsUnit = null) : ICommand;

/// <summary>J (D-7): <paramref name="SortOrder"/> 0 = max + 1 within the attribute; a taken order → 409.</summary>
/// <summary>INV3-UA (U2): <see cref="UomId"/> required for a unit attribute, refused otherwise.</summary>
public sealed record AddAttributeValueCommand(Guid AttributeId, string Value, string Code, int SortOrder, Guid? UomId = null) : ICommand<Guid>;

/// <summary>INV3-UA (U8): <see cref="UomId"/> locked once a variant uses the value.</summary>
public sealed record UpdateAttributeValueCommand(
    Guid AttributeId, Guid ValueId, string Value, string Code, int SortOrder, bool IsActive, Guid? UomId = null) : ICommand;

public sealed record UomConversionItem(Guid Id, Guid FromUomId, Guid ToUomId, decimal Factor);

public sealed record GetUomConversionsQuery : IQuery<IReadOnlyList<UomConversionItem>>;

public sealed record CreateUomConversionCommand(Guid FromUomId, Guid ToUomId, decimal Factor) : ICommand<Guid>;

public sealed record UpdateUomConversionCommand(Guid Id, decimal Factor) : ICommand;

public sealed record DeleteUomConversionCommand(Guid Id) : ICommand;

/// <summary>The prototype's "try it": how a quantity in a unit becomes stock units for an item.</summary>
public sealed record UomConversionTest(Guid ItemId, Guid UomId, Guid StockUomId, decimal Factor, string Source, decimal? Qty, decimal? StockQty);

public sealed record TestUomConversionQuery(Guid ItemId, Guid UomId, decimal? Qty) : IQuery<UomConversionTest>;
