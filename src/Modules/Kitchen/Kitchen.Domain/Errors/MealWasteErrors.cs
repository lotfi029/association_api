using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class MealWasteErrors
{
    public static readonly Error BatchNotFound = Error.NotFound("MealWaste.BatchNotFound", "Meal batch was not found.");

    public static readonly Error InsufficientStock = Error.Conflict(
        "MealWaste.InsufficientStock", "The write-off quantity exceeds what is currently remaining in this meal batch.");
}
