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

    /// <summary>KW-A: a readiness transition on an order that is not AwaitingMaterials.</summary>
    public static readonly Error NotAwaitingMaterials = Error.Conflict(
        "Production.NotAwaitingMaterials", "This production order is not awaiting materials.");
    public static readonly Error NoItems = Error.Conflict("Production.NoItems", "A production order needs at least one line before it can be produced.");

    public static readonly Error MealNotFound = Error.BadRequest("Production.MealNotFound", "Meal was not found.");
    public static readonly Error MealInactive = Error.Conflict("Production.MealInactive", "This meal is inactive.");

    /// <summary>K7 exit criterion: names the products that came up short, all-or-nothing - no
    /// consumption or ledger row is written for ANY line when even one line is insufficient.
    /// Parameterized, no resx entry, per LEAVE-2's own convention.</summary>
    public static Error InsufficientStock(IReadOnlyList<Guid> productIds) => Error.Conflict(
        "Production.InsufficientStock", $"Insufficient stock for product(s): {string.Join(", ", productIds)}.");
}
