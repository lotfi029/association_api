using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class DeliveryErrors
{
    public static readonly Error NotFound = Error.NotFound("Delivery.NotFound", "Kitchen delivery was not found.");
    public static readonly Error AlreadyReceived = Error.Conflict("Delivery.AlreadyReceived", "This delivery has already been received.");
    public static readonly Error LineNotFound = Error.NotFound("Delivery.LineNotFound", "Kitchen delivery line was not found.");

    public static readonly Error ReceivedExceedsIssued = Error.BadRequest(
        "Delivery.ReceivedExceedsIssued", "The received quantity cannot exceed the issued quantity.");

    public static readonly Error ShortfallReasonRequired = Error.BadRequest(
        "Delivery.ShortfallReasonRequired", "A reason is required when the received quantity is less than the issued quantity.");
}
