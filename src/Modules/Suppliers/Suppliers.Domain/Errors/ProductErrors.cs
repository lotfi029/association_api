using SharedKernel;

namespace Suppliers.Domain.Errors;

/// <summary>
/// split-sup-ben Phase 3/C4: a local copy of Inventory's own <c>Product.NotFound</c> - the only
/// Inventory <c>Error</c> that crosses this boundary (<c>LinkSupplierProductHandler</c>'s own
/// product-exists check, via <c>IProductDirectory</c>). Identical <c>Code</c>/<c>Description</c>/
/// <c>ErrorType</c> to Inventory's original, since the original type is <c>internal</c> to
/// <c>Inventory.Domain</c> and cannot be referenced directly (CLAUDE.md's own rule: no module
/// references another module at any layer).
/// </summary>
internal static class ProductErrors
{
    public static readonly Error NotFound = Error.NotFound("Product.NotFound", "Product was not found.");
}
