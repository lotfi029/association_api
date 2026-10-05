using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class TransferErrors
{
    /// <summary>RV3 (INV-F14): was a misleading 404 Warehouse.NotFound.</summary>
    public static readonly Error SameWarehouse = Error.BadRequest("Transfer.SameWarehouse", "The source and destination warehouses must be different.");

    /// <summary>RV3 (INV-F5): FR-UOM-002.</summary>
    public static readonly Error QuantityMustBeInteger = Error.BadRequest("Transfer.QuantityMustBeInteger", "This product's unit does not allow fractional quantities.");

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

    /// <summary>INV-FIX-4/H4. A caller-supplied <c>TransferItemId</c> that does not belong to this
    /// transfer used to be silently ignored (the handler's own dictionary lookup only ever reads
    /// keys that exist among the transfer's real items) - rejected instead, since silently
    /// ignoring part of a caller's request is worse than telling them about it.</summary>
    public static readonly Error UnknownItem = Error.BadRequest("Transfer.UnknownItem", "One or more items do not belong to this transfer.");
}
