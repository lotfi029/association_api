using SharedKernel;

namespace Inventory.Domain.Errors;

/// <summary>INV3 P2: items, variants, attributes and unit conversions. Item.NotFound / code taken reuse ProductErrors'
/// codes (never renamed).</summary>
internal static class ItemErrors
{
    public static readonly Error GroupNotFound = Error.BadRequest("Item.GroupNotFound", "The item group was not found or is inactive.");

    public static readonly Error UomNotFound = Error.BadRequest("Item.UomNotFound", "The unit was not found or is inactive.");

    public static readonly Error UomLocked = Error.Conflict("Item.UomLocked", "Stock has moved for this item; its stock unit can no longer change.");
    public static readonly Error UomOpenWork = Error.Conflict("Item.UomOpenWork", "A draft or in-transit document, or an open purchase order, names this item; finish or cancel it before changing the stock unit.");

    /// <summary>association_docs#235: asking which items run low without a permission that reads the balances.</summary>
    public static readonly Error BelowMinimumNotPermitted = Error.Forbidden(
        "Item.BelowMinimumNotPermitted", "You do not hold permission to see which items are below their reorder level.");

    public static readonly Error IsTemplate = Error.BadRequest("Item.IsTemplate", "A template is never stocked; pick one of its variants.");

    public static readonly Error TemplateHasActiveVariants = Error.Conflict(
        "Item.TemplateHasActiveVariants", "Deactivate the template's variants first.");

    public static readonly Error TemplateAttributesRequired = Error.BadRequest(
        "Item.TemplateAttributesRequired", "A template needs at least one attribute.");

    public static readonly Error LendableLocked = Error.Conflict(
        "Item.LendableLocked", "Stock or units exist for this item; its lending flag can no longer change.");

    public static readonly Error LendableNeedsWholeUnit = Error.BadRequest(
        "Item.LendableNeedsWholeUnit", "A lending item's stock unit must not allow fractions.");

    public static readonly Error VariantTemplateRequired = Error.BadRequest(
        "Variant.TemplateRequired", "Variants can only be made of a template item.");

    public static readonly Error VariantMissingAttribute = Error.BadRequest(
        "Variant.MissingAttribute", "Every attribute of the template needs exactly one value.");

    public static readonly Error VariantValueNotOfAttribute = Error.BadRequest(
        "Variant.ValueNotOfAttribute", "A value does not belong to its attribute, or is inactive.");

    public static readonly Error VariantDuplicateCombination = Error.Conflict(
        "Variant.DuplicateCombination", "A variant with this combination already exists.");

    public static readonly Error VariantLendableFromTemplate = Error.BadRequest(
        "Variant.LendableFromTemplate", "A variant takes its lending flag from its template; change it there.");

    public static readonly Error AttributeNotFound = Error.NotFound("ItemAttribute.NotFound", "The attribute was not found.");

    public static readonly Error AttributeNameTaken = Error.Conflict("ItemAttribute.NameTaken", "An attribute with this name already exists.");

    public static readonly Error AttributeValueNotFound = Error.NotFound("AttributeValue.NotFound", "The attribute value was not found.");

    public static readonly Error AttributeValueDuplicate = Error.Conflict(
        "AttributeValue.Duplicate", "This attribute already has a value with this name or code.");

    public static readonly Error AttributeValueCodeLocked = Error.Conflict(
        "AttributeValue.CodeLocked", "Variants use this value; its code can't change.");

    // INV3-UA: the unit attribute (U1-U8).
    public static readonly Error AttributeKindLocked = Error.Conflict(
        "ItemAttribute.KindLocked", "The attribute already has values; whether it is a unit attribute can't change.");

    public static readonly Error AttributeValueUomRequired = Error.BadRequest(
        "AttributeValue.UomRequired", "A unit attribute's value needs a unit of measure.");

    public static readonly Error AttributeValueUomNotAllowed = Error.BadRequest(
        "AttributeValue.UomNotAllowed", "Only a unit attribute's value can name a unit of measure.");

    public static readonly Error AttributeValueUomDuplicate = Error.Conflict(
        "AttributeValue.UomDuplicate", "This attribute already has a value with this unit.");

    public static readonly Error AttributeValueUomLocked = Error.Conflict(
        "AttributeValue.UomLocked", "Variants use this value; its unit can't change.");

    public static readonly Error UnitAttributeDuplicate = Error.BadRequest(
        "Item.UnitAttributeDuplicate", "A template can have only one unit attribute.");

    // ITEM-ATTR: attributes on an item at any time.
    public static readonly Error VariantNoAttributes = Error.BadRequest(
        "Item.VariantNoAttributes", "A variant takes its attributes from its template; add the attribute to the template.");

    public static readonly Error AttributeAlreadyOnItem = Error.Conflict(
        "Item.AttributeAlreadyOnItem", "This attribute is already on the item.");

    public static readonly Error AttributeNotOnItem = Error.NotFound(
        "Item.AttributeNotOnItem", "This attribute is not on the item.");

    public static readonly Error TooManyAttributes = Error.BadRequest(
        "Item.TooManyAttributes", "An item can have at most five attributes.");

    public static readonly Error AttributeInUse = Error.Conflict(
        "Item.AttributeInUse", "Variants of this item use this attribute; it can't be removed.");

    public static readonly Error ConversionNotFound = Error.NotFound("UomConversion.NotFound", "The conversion was not found.");

    public static readonly Error ConversionSameUnit = Error.BadRequest("UomConversion.SameUnit", "A conversion needs two different units.");

    public static readonly Error ConversionDuplicate = Error.Conflict(
        "UomConversion.Duplicate", "A conversion between these two units already exists (in either direction).");

    public static readonly Error NoConversion = Error.BadRequest("Uom.NoConversion", "There is no conversion from this unit to the item's stock unit.");

    public static readonly Error FractionNotAllowed = Error.BadRequest("Uom.FractionNotAllowed", "This unit takes whole numbers only.");

    public static readonly Error UomInUse = Error.Conflict("Uom.InUse", "This unit is an item's stock unit; it can't be deactivated.");

    public static readonly Error ItemUomIsStockUnit = Error.BadRequest("ItemUom.IsStockUnit", "The stock unit needs no conversion.");

    public static readonly Error ItemUomDuplicate = Error.Conflict("ItemUom.Duplicate", "This item already has a conversion for this unit.");

    public static readonly Error ItemUomNotFound = Error.NotFound("ItemUom.NotFound", "The item has no conversion for this unit.");
}
