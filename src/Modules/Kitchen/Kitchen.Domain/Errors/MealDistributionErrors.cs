using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class MealDistributionErrors
{
    public static readonly Error NotFound = Error.NotFound("MealDistribution.NotFound", "Meal distribution was not found.");
    public static readonly Error LineNotFound = Error.NotFound("MealDistribution.LineNotFound", "Meal distribution line was not found.");
    public static readonly Error NotDraft = Error.Conflict("MealDistribution.NotDraft", "This distribution is not a draft; it can no longer be edited.");
    public static readonly Error NoItems = Error.Conflict("MealDistribution.NoItems", "A distribution needs at least one line before it can be confirmed.");

    public static readonly Error MealNotFound = Error.BadRequest("MealDistribution.MealNotFound", "Meal was not found.");

    public static readonly Error BeneficiaryRequired = Error.BadRequest(
        "MealDistribution.BeneficiaryRequired", "A beneficiary id is required for a line on a Beneficiaries-mode distribution.");

    public static readonly Error BeneficiaryNotAllowed = Error.BadRequest(
        "MealDistribution.BeneficiaryNotAllowed", "A beneficiary id is not allowed for a line on a Bulk-mode distribution.");

    public static readonly Error BeneficiaryNotFound = Error.BadRequest("MealDistribution.BeneficiaryNotFound", "Beneficiary was not found.");
    public static readonly Error BeneficiaryInactive = Error.Conflict("MealDistribution.BeneficiaryInactive", "This beneficiary is inactive.");

    /// <summary>Parameterized - names every meal that came up short, all-or-nothing. An Error.Args
    /// template with a resx entry (RV6, INV-F12).</summary>
    public static Error InsufficientStock(IReadOnlyList<Guid> mealIds) => Error.Conflict(
        "MealDistribution.InsufficientStock", "Insufficient available meal batches for meal(s): {0}.")
        with
    { Args = [string.Join(", ", mealIds)] }; // RV6 (INV-F12)
}
