using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class ProductionErrors
{
    public static readonly Error NotFound = Error.NotFound("Production.NotFound", "Production order was not found.");
    public static readonly Error LineNotFound = Error.NotFound("Production.LineNotFound", "Production order line was not found.");
    public static readonly Error NotDraft = Error.Conflict("Production.NotDraft", "This production order is not a draft; it can no longer be edited.");
    public static readonly Error NoItems = Error.Conflict("Production.NoItems", "A production order needs at least one line before it can be produced.");

    public static readonly Error MealNotFound = Error.BadRequest("Production.MealNotFound", "Meal was not found.");
    public static readonly Error MealInactive = Error.Conflict("Production.MealInactive", "This meal is inactive.");

    /// <summary>K7 exit criterion: names the products that came up short, all-or-nothing - no
    /// consumption or ledger row is written for ANY line when even one line is insufficient.
    /// Parameterized, no resx entry, per LEAVE-2's own convention.</summary>
    public static Error InsufficientStock(IReadOnlyList<Guid> productIds) => Error.Conflict(
        "Production.InsufficientStock", $"Insufficient stock for product(s): {string.Join(", ", productIds)}.");
}
