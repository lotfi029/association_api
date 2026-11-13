using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class ProductErrors
{
    public static readonly Error NotFound = Error.NotFound("Product.NotFound", "Product was not found.");

    /// <summary>UOM: the Kitchen and purchase orders work in the product's default unit; an item without one is refused there.</summary>
    public static readonly Error DefaultUnitMissing = Error.Conflict(
        "Product.DefaultUnitMissing", "Set the product's default unit first.");

    public static readonly Error SkuTaken = Error.Conflict("Product.SkuTaken", "This SKU is already in use.");

    public static readonly Error CategoryNotFound = Error.BadRequest("Product.CategoryNotFound", "Category was not found.");

    public static readonly Error UnitOfMeasureNotFound = Error.BadRequest("Product.UnitOfMeasureNotFound", "Unit of measure was not found.");

    /// <summary>RV3 (INV-F2): stock has already moved for this product, so its unit is fixed.</summary>
    public static readonly Error UnitLocked = Error.Conflict(
        "Product.UnitLocked", "Stock has already moved for this product; its unit of measure can no longer change.");

    /// <summary>LR (D12): a lendable product is only lent, never distributed, transferred, returned to a supplier or counted.</summary>
    public static readonly Error IsLendable = Error.BadRequest("Product.IsLendable", "This product is lendable; it can only be lent, not used in this document.");

    /// <summary>LR (D-L10): turning the flag on needs registered units equal to the stock (or registerExisting).</summary>
    /// <summary>RVF: stock of the product sits in a kitchen store - lending is main-warehouse only, units there would be stranded.</summary>
    public static readonly Error LendableKitchenStoreStock = Error.Conflict(
        "Product.LendableKitchenStoreStock", "Some of this item's stock is in a kitchen store - lending is from main warehouses only. Move it first.");

    /// <summary>RVF: more than 500 units would be created at once (the register route's ceiling).</summary>
    public static readonly Error LendableTooManyUnits = Error.Conflict(
        "Product.LendableTooManyUnits", "More than 500 units would be created at once - register them in parts.");

    public static readonly Error LendableUnitsMismatch = Error.Conflict(
        "Product.LendableUnitsMismatch", "The stock of this product does not match its registered units; register the remaining stock first.");

    /// <summary>LR: turning the flag off needs no unit that is not retired or voided.</summary>
    public static readonly Error HasLendableUnits = Error.Conflict("Product.HasLendableUnits", "This product still has lendable units.");

    /// <summary>LR-FIX-1 (D7): open documents that hold this product block turning the flag on.</summary>
    public static Error LendableOpenDocuments(IEnumerable<string> numbers) => Error.Conflict(
        "Product.LendableOpenDocuments", "Open documents still hold this product; confirm or cancel them first.") with
    { Args = [string.Join("، ", numbers)] };
}
