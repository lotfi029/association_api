using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class PlanErrors
{
    public static readonly Error NotFound = Error.NotFound("Plan.NotFound", "Production plan was not found.");
    public static readonly Error LineNotFound = Error.NotFound("Plan.LineNotFound", "Production plan line was not found.");
    public static readonly Error NotDraft = Error.Conflict("Plan.NotDraft", "This plan is not a draft; it can no longer be edited.");
    public static readonly Error NotApproved = Error.Conflict("Plan.NotApproved", "This action requires the plan to be approved first.");
    public static readonly Error MealNotFound = Error.BadRequest("Plan.MealNotFound", "Meal was not found.");

    /// <summary>KW-A (K4): a Closed plan cannot be released.</summary>
    public static readonly Error Closed = Error.Conflict("Plan.Closed", "This plan is closed.");

    public static readonly Error NoShortages = Error.Conflict(
        "Plan.NoShortages", "This plan has no shortages against current kitchen stock; there is nothing to request.");

    /// <summary>R4: every line already has a live (non-Cancelled) production order - generating
    /// again would do nothing.</summary>
    /// <summary>RV4 (KIT-L6): a plan needs at least one line before it can be approved.</summary>
    public static readonly Error NoLines = Error.Conflict("Plan.NoLines", "The plan has no lines; add at least one before approving it.");

    public static readonly Error NothingToGenerate = Error.Conflict(
        "Plan.NothingToGenerate", "Every line in this plan already has a live production order; there is nothing to generate.");

    /// <summary>KFIX-1/F4: this plan already has a live (Draft/Submitted/PartiallyIssued)
    /// generated request - the partial unique index
    /// <c>IX_MaterialRequests_SourcePlanId_Live</c> is what "live" means at the database layer.</summary>
    public static readonly Error ShortageRequestExists = Error.Conflict(
        "Plan.ShortageRequestExists", "This plan already has an open shortage request; cancel it before generating another.");
}
