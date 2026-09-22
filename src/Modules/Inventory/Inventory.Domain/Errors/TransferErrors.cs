using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class TransferErrors
{
    public static readonly Error NotFound = Error.NotFound("Transfer.NotFound", "Stock transfer was not found.");
    public static readonly Error ItemNotFound = Error.NotFound("Transfer.ItemNotFound", "Transfer line was not found.");
    public static readonly Error NotDraft = Error.Conflict("Transfer.NotDraft", "This transfer is not a draft; it can no longer be edited.");
    public static readonly Error NotDispatched = Error.Conflict("Transfer.NotDispatched", "This transfer has not been dispatched.");
    public static readonly Error NoItems = Error.Conflict("Transfer.NoItems", "A transfer needs at least one line before it can be dispatched.");
    public static readonly Error AlreadyReceivedOrCancelled = Error.Conflict("Transfer.AlreadyReceivedOrCancelled", "This transfer has already been received or cancelled.");
    public static readonly Error ProductNotFound = Error.BadRequest("Transfer.ProductNotFound", "Product was not found.");
    public static readonly Error InsufficientStock = Error.Conflict("Transfer.InsufficientStock", "Insufficient stock is available in the source warehouse.");
    public static readonly Error DiscrepancyReasonRequired = Error.BadRequest("Transfer.DiscrepancyReasonRequired", "A reason is required when the received quantity differs from the dispatched quantity.");
    public static readonly Error ReceivedQuantityExceedsDispatched = Error.BadRequest("Transfer.ReceivedQuantityExceedsDispatched", "The received quantity cannot exceed the dispatched quantity.");
}
