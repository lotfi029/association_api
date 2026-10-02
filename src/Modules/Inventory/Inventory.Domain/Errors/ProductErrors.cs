using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class ProductErrors
{
    public static readonly Error NotFound = Error.NotFound("Product.NotFound", "Product was not found.");

    public static readonly Error SkuTaken = Error.Conflict("Product.SkuTaken", "This SKU is already in use.");

    public static readonly Error CategoryNotFound = Error.BadRequest("Product.CategoryNotFound", "Category was not found.");

    public static readonly Error UnitOfMeasureNotFound = Error.BadRequest("Product.UnitOfMeasureNotFound", "Unit of measure was not found.");

    /// <summary>RV3 (INV-F2): stock has already moved for this product, so its unit is fixed.</summary>
    public static readonly Error UnitLocked = Error.Conflict(
        "Product.UnitLocked", "Stock has already moved for this product; its unit of measure can no longer change.");
}
