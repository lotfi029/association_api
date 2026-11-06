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

    /// <summary>INV-FIX-5/M8. Previously only checked at confirm time - a Draft could be created
    /// and lines added against an inactive or non-routing kind, only to fail at confirm after all
    /// that work. Checked at create and header-update time too, so the caller finds out
    /// immediately.</summary>
    public static readonly Error ContributionKindInactive = Error.BadRequest(
        "Receipt.ContributionKindInactive", "The chosen contribution kind is inactive.");

    /// <summary>INV-FIX-5/M8, matching Distribution.QuantityMustBeInteger's own shape.</summary>
    public static readonly Error QuantityMustBeInteger = Error.BadRequest(
        "Receipt.QuantityMustBeInteger", "This product's unit does not allow fractional quantities.");

    public static readonly Error BatchNumberRequired = Error.BadRequest(
        "Receipt.BatchNumberRequired", "Batch number and expiry date are required for a batch-tracked product.");

    /// <summary>INV-FIX-7/R12. <c>ProductBatch.UntrackedBatchNumber</c> ("(none)") is ADR-INV-003's
    /// own reserved literal for the one implicit batch a non-batch-tracked product keys stock by -
    /// a batch-tracked product's line must never use it, or its real batch would collide with (or
    /// hide behind) that convention.</summary>
    public static readonly Error ReservedBatchNumber = Error.BadRequest(
        "Receipt.ReservedBatchNumber", "This batch number is reserved for non-batch-tracked products and cannot be used here.");

    public static readonly Error AlreadyMovedOn = Error.Conflict(
        "Receipt.AlreadyMovedOn", "Some of this receipt's stock has already moved on; cancellation is not possible. Use a stock adjustment instead.");

    public static readonly Error SupplierNotFound = Error.BadRequest("Receipt.SupplierNotFound", "Supplier was not found.");

    /// <summary>KS-A2 (P9): the linked purchase order must be Sent or PartiallyReceived, in the same
    /// warehouse and from the same supplier.</summary>
    public static readonly Error PurchaseOrderMismatch = Error.Conflict(
        "Receipt.PurchaseOrderMismatch", "The purchase order is not open for receiving, or its warehouse or supplier differs.");
    public static readonly Error ContributionKindNotFound = Error.BadRequest("Receipt.ContributionKindNotFound", "Contribution kind was not found.");
    public static readonly Error ProductNotFound = Error.BadRequest("Receipt.ProductNotFound", "Product was not found.");

    /// <summary>LR (plan §4.1): serials, when given, are one per unit.</summary>
    public static readonly Error SerialCountMismatch = Error.BadRequest("Receipt.SerialCountMismatch", "The number of serial numbers must equal the quantity.");
}
