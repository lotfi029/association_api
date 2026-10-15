using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class KitchenIssueErrors
{
    public static readonly Error NotFound = Error.NotFound("KitchenIssue.NotFound", "Kitchen issue was not found.");
    public static readonly Error ItemNotFound = Error.NotFound("KitchenIssue.ItemNotFound", "Kitchen issue line was not found.");
    public static readonly Error NotDraft = Error.Conflict("KitchenIssue.NotDraft", "This kitchen issue is not a draft; it can no longer be edited.");
    public static readonly Error NoItems = Error.Conflict("KitchenIssue.NoItems", "A kitchen issue needs at least one line before it can be confirmed.");

    public static readonly Error KitchenNotFound = Error.BadRequest("KitchenIssue.KitchenNotFound", "Kitchen was not found.");
    public static readonly Error KitchenInactive = Error.Conflict("KitchenIssue.KitchenInactive", "This kitchen is inactive.");
    /// <summary>KS-A1 (S5): a kitchen with an active kitchen store issues only from its own store(s).</summary>
    public static readonly Error WarehouseNotKitchenStore = Error.BadRequest(
        "KitchenIssue.WarehouseNotKitchenStore", "This kitchen has its own store; issue from the kitchen's store.");
    public static readonly Error WarehouseInactive = Error.Conflict("KitchenIssue.WarehouseInactive", "This warehouse is inactive.");

    /// <summary>KXF-6 (P7): <c>GET /api/inventory/kitchen-requests/{id}</c> - an unknown id or a Kitchen Draft (Inventory
    /// sees a request only once it is submitted).</summary>
    public static readonly Error KitchenRequestNotFound = Error.NotFound("KitchenRequest.NotFound", "Kitchen material request was not found.");

    public static readonly Error RequestNotFound = Error.BadRequest("KitchenIssue.RequestNotFound", "Material request was not found.");
    public static readonly Error RequestKitchenMismatch = Error.BadRequest(
        "KitchenIssue.RequestKitchenMismatch", "This request does not belong to the issue's kitchen.");

    /// <summary>K0 disagreement 8/re-checked at both Create and Confirm (H9/C11's own "never trust
    /// draft-time state" discipline) - the request must still be Submitted or PartiallyIssued.</summary>
    public static readonly Error RequestNotOpen = Error.Conflict(
        "KitchenIssue.RequestNotOpen", "This request is no longer open for issuing (it is not Submitted or PartiallyIssued).");

    public static readonly Error ProductNotFound = Error.BadRequest("KitchenIssue.ProductNotFound", "Product was not found.");
    public static readonly Error ProductInactive = Error.Conflict("KitchenIssue.ProductInactive", "One or more products on this issue are inactive.");
    public static readonly Error QuantityMustBeInteger = Error.BadRequest(
        "KitchenIssue.QuantityMustBeInteger", "This product's unit does not allow fractional quantities.");

    public static readonly Error InsufficientStock = Error.Conflict("KitchenIssue.InsufficientStock", "Insufficient stock is available in this warehouse.");
    public static readonly Error BatchExpired = Error.Conflict("KitchenIssue.BatchExpired", "An allocated batch is expired.");
    public static readonly Error BatchNotFound = Error.BadRequest("KitchenIssue.BatchNotFound", "Batch was not found for this product.");
    public static readonly Error OverrideAllocationNotPermitted = Error.Forbidden(
        "KitchenIssue.OverrideAllocationNotPermitted", "You do not hold permission to override batch allocation.");

    /// <summary>INV-FIX-1/H9/C11's own re-run shape, ported: Confirm's own FEFO re-run (against
    /// current stock, for every non-overridden line) came up short. An Error.Args template with a
    /// resx entry (RV6, INV-F12).</summary>
    public static Error InsufficientStockForReallocation(Guid productId, decimal shortfall) => Error.Conflict(
        "KitchenIssue.InsufficientStockForReallocation",
        "Re-allocating product {0} at confirmation came up {1} short of what this issue's lines request.")
        with
    { Args = [productId.ToString(), shortfall.ToString(System.Globalization.CultureInfo.InvariantCulture)] }; // RV6 (INV-F12)
}
