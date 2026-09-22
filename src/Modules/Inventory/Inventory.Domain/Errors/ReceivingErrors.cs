using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class ReceivingErrors
{
    public static readonly Error NotFound = Error.NotFound("Receipt.NotFound", "Stock receipt was not found.");
    public static readonly Error ItemNotFound = Error.NotFound("Receipt.ItemNotFound", "Receipt line was not found.");
    public static readonly Error NotDraft = Error.Conflict("Receipt.NotDraft", "This receipt is not a draft; it can no longer be edited.");
    public static readonly Error NotConfirmed = Error.Conflict("Receipt.NotConfirmed", "This receipt is not confirmed.");
    public static readonly Error NoItems = Error.Conflict("Receipt.NoItems", "A receipt needs at least one line before it can be confirmed.");

    public static readonly Error KindDoesNotRouteToInventory = Error.Conflict(
        "Receipt.KindDoesNotRouteToInventory", "The chosen contribution kind does not route to inventory stock.");

    public static readonly Error BatchNumberRequired = Error.BadRequest(
        "Receipt.BatchNumberRequired", "Batch number and expiry date are required for a batch-tracked product.");

    public static readonly Error AlreadyMovedOn = Error.Conflict(
        "Receipt.AlreadyMovedOn", "Some of this receipt's stock has already moved on; cancellation is not possible. Use a stock adjustment instead.");

    public static readonly Error SupplierNotFound = Error.BadRequest("Receipt.SupplierNotFound", "Supplier was not found.");
    public static readonly Error ContributionKindNotFound = Error.BadRequest("Receipt.ContributionKindNotFound", "Contribution kind was not found.");
    public static readonly Error ProductNotFound = Error.BadRequest("Receipt.ProductNotFound", "Product was not found.");
}
