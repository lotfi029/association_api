using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class KitchenReturnReceiptErrors
{
    public static readonly Error NotFound = Error.NotFound("KitchenReturnReceipt.NotFound", "Kitchen return receipt was not found.");
    public static readonly Error AlreadyReceived = Error.Conflict("KitchenReturnReceipt.AlreadyReceived", "This receipt has already been received.");
    public static readonly Error LineNotFound = Error.NotFound("KitchenReturnReceipt.LineNotFound", "Kitchen return receipt line was not found.");

    public static readonly Error ReceivedExceedsReturned = Error.BadRequest(
        "KitchenReturnReceipt.ReceivedExceedsReturned", "The received quantity cannot exceed the returned quantity.");

    public static readonly Error ShortfallReasonRequired = Error.BadRequest(
        "KitchenReturnReceipt.ShortfallReasonRequired", "A reason is required when the received quantity is less than the returned quantity.");
}
