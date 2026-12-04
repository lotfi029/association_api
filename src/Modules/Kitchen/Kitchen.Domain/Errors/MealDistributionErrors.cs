using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class MealDistributionErrors
{
    public static readonly Error NotFound = Error.NotFound("MealDistribution.NotFound", "Meal distribution was not found.");
    public static readonly Error LineNotFound = Error.NotFound("MealDistribution.LineNotFound", "Meal distribution line was not found.");
    public static readonly Error NotDraft = Error.Conflict("MealDistribution.NotDraft", "This distribution is not a draft; it can no longer be edited.");
    public static readonly Error ProofNotAllowed = Error.Conflict(
        "MealDistribution.ProofNotAllowed", "A delivery proof is attached once the distribution is dispatched or delivered.");
    public static readonly Error ProofNotFound = Error.NotFound("MealDistribution.ProofNotFound", "This distribution has no delivery proof.");
    public static readonly Error ProofInvalid = Error.BadRequest(
        "MealDistribution.ProofInvalid", "The proof must be a non-empty .jpg, .jpeg, .png or .pdf file of at most 10 MB whose content matches its type.");
    public static readonly Error NoItems = Error.Conflict("MealDistribution.NoItems", "A distribution needs at least one line before it can be confirmed.");

    public static readonly Error MealNotFound = Error.BadRequest("MealDistribution.MealNotFound", "Meal was not found.");

    /// <summary>Production rework (D10): a line names a production line of another meal, or one that doesn't exist.</summary>
    public static readonly Error ProductionLineInvalid = Error.BadRequest(
        "MealDistribution.ProductionLineInvalid", "The production line was not found or is not of this meal.");

    public static readonly Error BeneficiaryRequired = Error.BadRequest(
        "MealDistribution.BeneficiaryRequired", "A beneficiary id is required for a line on a Beneficiaries-mode distribution.");

    public static readonly Error BeneficiaryNotAllowed = Error.BadRequest(
        "MealDistribution.BeneficiaryNotAllowed", "A beneficiary id is not allowed for a line on a Bulk-mode distribution.");

    public static readonly Error BeneficiaryNotFound = Error.BadRequest("MealDistribution.BeneficiaryNotFound", "Beneficiary was not found.");
    public static readonly Error BeneficiaryInactive = Error.Conflict("MealDistribution.BeneficiaryInactive", "This beneficiary is inactive.");

    // MSP: meals to a sponsor - one donor per line, Sponsor mode only.
    public static readonly Error SponsorRequired = Error.BadRequest("MealDistribution.SponsorRequired", "A sponsor is required for a line on a Sponsor-mode distribution.");
    public static readonly Error SponsorNotAllowed = Error.BadRequest("MealDistribution.SponsorNotAllowed", "A sponsor is allowed only on a Sponsor-mode distribution.");
    public static readonly Error SponsorNotFound = Error.BadRequest("MealDistribution.SponsorNotFound", "Sponsor was not found.");
    public static readonly Error SponsorInactive = Error.Conflict("MealDistribution.SponsorInactive", "This sponsor is inactive.");
    public static readonly Error SponsorIsVendor = Error.Conflict("MealDistribution.SponsorIsVendor", "A vendor can't receive meals; choose a sponsor or donor.");

    /// <summary>Parameterized - names every meal that came up short, all-or-nothing. An Error.Args
    /// template with a resx entry (RV6, INV-F12).</summary>
    /// KV2-K8: the meals are named (never ids on screen, R1).
    public static Error InsufficientStock(IReadOnlyList<string> mealNames) => Error.Conflict(
        "MealDistribution.InsufficientStock", "Insufficient available meal batches for meal(s): {0}.")
        with
    { Args = [string.Join("، ", mealNames)] }; // RV6 (INV-F12)

    public static readonly Error DestinationRequired = Error.BadRequest("MealDistribution.DestinationRequired", "Choose the destination.");
    public static readonly Error RecipientNoteRequired = Error.BadRequest("MealDistribution.RecipientNoteRequired", "A bulk distribution needs a description of who received it.");
    public static readonly Error InvalidTransition = Error.Conflict("MealDistribution.InvalidTransition", "The distribution can't do that in its current status.");
    public static readonly Error CancelReasonRequired = Error.BadRequest("MealDistribution.CancelReasonRequired", "A reason is required to cancel a dispatched distribution.");
    public static readonly Error QuantityMustBePositive = Error.BadRequest("MealDistribution.QuantityMustBePositive", "Servings must be a whole number above zero.");
    public static readonly Error ShortfallReasonRequired = Error.BadRequest("MealDistribution.ShortfallReasonRequired", "A reason is required when fewer servings were delivered than dispatched.");
    public static readonly Error OverrideNotPermitted = Error.Forbidden("MealDistribution.OverrideNotPermitted", "Choosing the batch needs Kitchen.MealDistributions.OverrideBatch.");
    public static readonly Error OverrideBatchInvalid = Error.Conflict("MealDistribution.OverrideBatchInvalid", "The chosen batch is not of this meal, is expired or has too few servings.");
}
