using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class AdjustmentErrors
{
    /// <summary>RV3 (INV-F5): FR-UOM-002.</summary>
    public static readonly Error QuantityMustBeInteger = Error.BadRequest("Adjustment.QuantityMustBeInteger", "This product's unit does not allow fractional quantities.");

    public static readonly Error NotFound = Error.NotFound("Adjustment.NotFound", "Stock adjustment was not found.");
    public static readonly Error ItemNotFound = Error.NotFound("Adjustment.ItemNotFound", "Adjustment line was not found.");
    public static readonly Error NotDraft = Error.Conflict("Adjustment.NotDraft", "This adjustment is not a draft; it can no longer be edited.");
    public static readonly Error NoItems = Error.Conflict("Adjustment.NoItems", "An adjustment needs at least one line before it can be confirmed.");
    public static readonly Error ReasonTextRequired = Error.BadRequest("Adjustment.ReasonTextRequired", "Reason text is required when the reason is Other.");
    public static readonly Error ProductNotFound = Error.BadRequest("Adjustment.ProductNotFound", "Product was not found.");
    public static readonly Error BatchNotFound = Error.BadRequest("Adjustment.BatchNotFound", "Batch was not found for this product.");

    public static readonly Error CannotConfirmOwnAdjustment = Error.Forbidden(
        "Adjustment.CannotConfirmOwnAdjustment", "This adjustment exceeds the approval threshold and requires a different user to confirm it.");

    /// <summary>INV-FIX-1/B5. Two lines for the same (product, batch) on one adjustment would
    /// apply the same delta twice at confirm - rejected at both add time and confirm time.
    /// Parameterized, no resx entry, per LEAVE-2's own convention for a factory-built
    /// message.</summary>
    public static Error DuplicateLine(Guid productId, Guid? batchId) => Error.Conflict(
        "Adjustment.DuplicateLine",
        batchId is { } b
            ? $"This adjustment already has a line for product {productId}, batch {b}."
            : $"This adjustment already has a line for product {productId}.");

    /// <summary>INV-FIX-2/C5(b). An untracked product's line counts the whole product, not one
    /// batch - a caller-supplied <c>BatchId</c> would be silently meaningless, so it is
    /// rejected instead.</summary>
    public static readonly Error BatchNotAllowedForUntrackedProduct = Error.BadRequest(
        "Adjustment.BatchNotAllowedForUntrackedProduct", "This product is not batch-tracked; do not name a batch for its adjustment line.");

    /// <summary>INV-FIX-1/B5. The line's own <c>SystemQuantity</c> snapshot no longer matches
    /// current stock - a receipt, distribution, or another confirmed adjustment moved it since
    /// this count was taken. The count is never silently re-based against the new value; the
    /// caller must re-count and re-submit. Parameterized, no resx entry, per LEAVE-2's own
    /// convention. Supersedes the removed <c>Adjustment.StockChangedConcurrently</c>, which fired
    /// only on the decrement side of the old raw-delta apply - this one covers every staleness
    /// case, both directions, and is the only one <c>ConfirmAdjustmentHandler</c> still
    /// returns.</summary>
    public static Error StockChangedSinceCount(Guid productId) => Error.Conflict(
        "Adjustment.StockChangedSinceCount", $"Stock for product {productId} has changed since this line's count was taken - re-count and resubmit.");
}
