using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class ProductionErrors
{
    public static readonly Error NotFound = Error.NotFound("Production.NotFound", "Production order was not found.");
    public static readonly Error LineNotFound = Error.NotFound("Production.LineNotFound", "Production order line was not found.");
    /// <summary>KW-A: the code is kept, the meaning widened - "the order is not open" (not Draft,
    /// AwaitingMaterials, Ready or MaterialsRejected), or not in a state this action allows.</summary>
    public static readonly Error NotDraft = Error.Conflict("Production.NotDraft", "This production order is not open; it can no longer be changed.");

    /// <summary>KW-A (K7): produce is blocked until the order's materials are in.</summary>
    public static readonly Error MaterialsNotReceived = Error.Conflict(
        "Production.MaterialsNotReceived", "The material request has not been fully received yet.");

    /// <summary>KW-A (K6): re-request needs MaterialsRejected orders, or orders waiting with no request.</summary>
    public static readonly Error NotRejected = Error.Conflict(
        "Production.NotRejected", "There are no orders whose materials were rejected or that are waiting without a request.");

    /// <summary>KS-A2 (P14): request-materials is for an order waiting for its purchase only.</summary>
    public static readonly Error NotAwaitingPurchase = Error.Conflict(
        "Production.NotAwaitingPurchase", "This production order is not waiting for a purchase.");

    /// <summary>KS-A2 (P13): the kitchen has several active stores - say which one buys.</summary>
    public static readonly Error StoreRequired = Error.BadRequest(
        "Production.StoreRequired", "Choose the kitchen store the purchase is for.");

    /// <summary>KS-A2 (P14): something is still missing; the missing lines are in the problem's
    /// <c>lines</c> member. The message is fixed text (resx); the numbers travel as data.</summary>
    public static Error MaterialsStillMissing(IReadOnlyList<object> lines) =>
        Error.Conflict("Production.MaterialsStillMissing", "Some ingredients are still missing from the kitchen and its store.")
        with
        { Extensions = new Dictionary<string, object?> { ["lines"] = lines } };

    /// <summary>KW-A: a readiness transition on an order that is not AwaitingMaterials.</summary>
    public static readonly Error NotAwaitingMaterials = Error.Conflict(
        "Production.NotAwaitingMaterials", "This production order is not awaiting materials.");
    public static readonly Error NoItems = Error.Conflict("Production.NoItems", "A production order needs at least one line before it can be produced.");

    public static readonly Error MealNotFound = Error.BadRequest("Production.MealNotFound", "Meal was not found.");
    public static readonly Error MealInactive = Error.Conflict("Production.MealInactive", "This meal is inactive.");

    /// <summary>K7 exit criterion: names the products that came up short, all-or-nothing - no consumption or ledger row is
    /// written for ANY line when even one line is insufficient. RV6 (INV-F12): an Error.Args template with a resx entry.
    /// KX + KXF-3 (L3): each short line named as text - the product's Arabic name, and for an extra line its <c>KXR_</c>
    /// number (<c>«سمن» (KXR_000001)</c>) - so the cook sees which shortage comes from an extra; never a GUID.</summary>
    public static Error InsufficientStockNamed(IReadOnlyList<string> lines) => Error.Conflict(
        "Production.InsufficientStock", "Insufficient stock for product(s): {0}.")
        with
    { Args = [string.Join(", ", lines)] };

    /// <summary>KX (FR-017.11, plan §3.5a): the order has extras still pending approval - their numbers in Args.</summary>
    public static Error ExtrasPending(IReadOnlyList<string> numbers) => Error.Conflict(
        "Production.ExtrasPending", "The order has extra materials still pending approval: {0}.")
        with
    { Args = [string.Join("، ", numbers)] };

    /// <summary>KXF-2 (M2): the order has APPROVED extras whose materials have not reached the kitchen yet - a request with
    /// something still to issue, or an open purchase order. Their numbers in Args.</summary>
    public static Error ExtrasOutstanding(IReadOnlyList<string> numbers) => Error.Conflict(
        "Production.ExtrasOutstanding", "The order has approved extra materials that have not reached the kitchen yet: {0}.")
        with
    { Args = [string.Join("، ", numbers)] };

    public static Error InsufficientStock(IReadOnlyList<Guid> productIds) => Error.Conflict(
        "Production.InsufficientStock", "Insufficient stock for product(s): {0}.")
        with
    { Args = [string.Join(", ", productIds)] }; // RV6 (INV-F12)
}
