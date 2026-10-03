using SharedKernel;

namespace Suppliers.Domain.Errors;

internal static class SupplierProductErrors
{
    public static readonly Error NotFound = Error.NotFound("SupplierProduct.NotFound", "This supplier-product link was not found.");

    /// <summary>RV3 (INV-F11): an unlinked (inactive) link cannot become the preferred supplier.</summary>
    public static readonly Error Inactive = Error.Conflict("SupplierProduct.Inactive", "This supplier-product link is unlinked; link it again first.");

    public static readonly Error AlreadyLinked =
        Error.Conflict("SupplierProduct.AlreadyLinked", "This product is already linked to this supplier.");
}
