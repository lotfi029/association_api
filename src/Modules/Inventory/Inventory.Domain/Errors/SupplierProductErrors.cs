using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class SupplierProductErrors
{
    public static readonly Error NotFound = Error.NotFound("SupplierProduct.NotFound", "This supplier-product link was not found.");

    public static readonly Error AlreadyLinked =
        Error.Conflict("SupplierProduct.AlreadyLinked", "This product is already linked to this supplier.");
}
