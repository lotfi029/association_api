using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class ReturnErrors
{
    public static readonly Error NotFound = Error.NotFound("Return.NotFound", "Stock return was not found.");
    public static readonly Error ItemNotFound = Error.NotFound("Return.ItemNotFound", "Return line was not found.");
    public static readonly Error NotDraft = Error.Conflict("Return.NotDraft", "This return is not a draft; it can no longer be edited.");
    public static readonly Error NotConfirmed = Error.Conflict("Return.NotConfirmed", "This return is not confirmed.");
    public static readonly Error NoItems = Error.Conflict("Return.NoItems", "A return needs at least one line before it can be confirmed.");
    public static readonly Error BeneficiaryNotFound = Error.BadRequest("Return.BeneficiaryNotFound", "Beneficiary was not found.");
    public static readonly Error SupplierNotFound = Error.BadRequest("Return.SupplierNotFound", "Supplier was not found.");
    public static readonly Error ProductNotFound = Error.BadRequest("Return.ProductNotFound", "Product was not found.");
    public static readonly Error BatchNotFound = Error.BadRequest("Return.BatchNotFound", "Batch was not found for this product.");

    public static readonly Error ExceedsDistributedQuantity = Error.Conflict(
        "Return.ExceedsDistributedQuantity", "This return exceeds what the beneficiary was distributed of this product.");

    public static readonly Error InsufficientStock = Error.Conflict("Return.InsufficientStock", "Insufficient stock is available to return to the supplier.");
}
