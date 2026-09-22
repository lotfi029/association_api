using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class AdjustmentErrors
{
    public static readonly Error NotFound = Error.NotFound("Adjustment.NotFound", "Stock adjustment was not found.");
    public static readonly Error ItemNotFound = Error.NotFound("Adjustment.ItemNotFound", "Adjustment line was not found.");
    public static readonly Error NotDraft = Error.Conflict("Adjustment.NotDraft", "This adjustment is not a draft; it can no longer be edited.");
    public static readonly Error NoItems = Error.Conflict("Adjustment.NoItems", "An adjustment needs at least one line before it can be confirmed.");
    public static readonly Error ReasonTextRequired = Error.BadRequest("Adjustment.ReasonTextRequired", "Reason text is required when the reason is Other.");
    public static readonly Error ProductNotFound = Error.BadRequest("Adjustment.ProductNotFound", "Product was not found.");
    public static readonly Error BatchNotFound = Error.BadRequest("Adjustment.BatchNotFound", "Batch was not found for this product.");

    public static readonly Error CannotConfirmOwnAdjustment = Error.Forbidden(
        "Adjustment.CannotConfirmOwnAdjustment", "This adjustment exceeds the approval threshold and requires a different user to confirm it.");

    public static readonly Error StockChangedConcurrently = Error.Conflict(
        "Adjustment.StockChangedConcurrently", "Stock has changed since this line's counted quantity was recorded.");
}
