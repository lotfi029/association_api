using SharedKernel;

namespace Suppliers.Domain.Errors;

internal static class SupplierErrors
{
    public static readonly Error NotFound = Error.NotFound("Supplier.NotFound", "Supplier was not found.");
}
