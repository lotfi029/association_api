using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class MealErrors
{
    public static readonly Error NotFound = Error.NotFound("Meal.NotFound", "Meal was not found.");

    /// <summary>KS-A2 (P1/P2): the sponsor must be an existing, active supplier or donor.</summary>
    public static readonly Error SponsorNotFound = Error.BadRequest("Meal.SponsorNotFound", "The sponsor was not found or is inactive.");

    /// <summary>PNK D13: the sponsor's type is not allowed by the line-sponsor rule (Args = the rule's Arabic name).</summary>
    public static Error SponsorTypeNotAllowed(string featureNameAr) =>
        Error.Conflict("Supplier.TypeNotAllowed", "This party's type is not allowed for {0}.") with { Args = [featureNameAr] };

}
