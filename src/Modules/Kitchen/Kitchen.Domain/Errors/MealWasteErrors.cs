using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class MealWasteErrors
{
    public static readonly Error NotFound = Error.NotFound("MealWaste.NotFound", "Meal waste was not found.");

    public static readonly Error BatchNotFound = Error.NotFound("MealWaste.BatchNotFound", "Meal batch was not found.");

    public static readonly Error InsufficientStock = Error.Conflict(
        "MealWaste.InsufficientStock", "The write-off quantity exceeds what is currently remaining in this meal batch.");

    /// <summary>KFIX-1/F5. A handler-level check, not a FluentValidation rule -
    /// <c>ValidationDecorator.CreateValidationError</c> always uses the failing property's name as
    /// <c>Error.Code</c>, so a resx entry keyed to a custom code would be unreachable from a
    /// validator. Matches every other "quantity must be whole" check in this module
    /// (<c>MealErrors.QuantityMustBeInteger</c>, <c>RequestErrors.QuantityMustBeInteger</c>).</summary>
    public static readonly Error QuantityMustBeWhole = Error.BadRequest(
        "MealWaste.QuantityMustBeWhole", "Meal quantities are whole servings.");

    /// <summary>Production rework (D10): a write-off names exactly one of a batch or a production line.</summary>
    public static readonly Error SourceRequired = Error.BadRequest("MealWaste.SourceRequired", "Choose either a meal batch or a production line.");

    public static readonly Error LineNotFound = Error.NotFound("MealWaste.LineNotFound", "Production line was not found.");

    public static readonly Error MoveInsufficient = Error.Conflict(
        "MealWaste.MoveInsufficient", "The production line does not have that many in-date servings to move.");

    public static readonly Error ReturnExceedsMoved = Error.Conflict(
        "MealWaste.ReturnExceedsMoved", "The production line does not have that many servings in warehouses to return.");
}
