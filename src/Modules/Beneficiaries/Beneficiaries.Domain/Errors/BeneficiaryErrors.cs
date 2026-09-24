using SharedKernel;

namespace Beneficiaries.Domain.Errors;

internal static class BeneficiaryErrors
{
    public static readonly Error NotFound = Error.NotFound("Beneficiary.NotFound", "Beneficiary was not found.");

    public static readonly Error NationalIdTaken =
        Error.Conflict("Beneficiary.NationalIdTaken", "This national ID is already in use by another active beneficiary.");

    public static readonly Error SocialStatusNotFound = Error.BadRequest("Beneficiary.SocialStatusNotFound", "Social status was not found.");

    public static readonly Error CaseTypeNotFound = Error.BadRequest("Beneficiary.CaseTypeNotFound", "Case type was not found.");

    // Beneficiary.Inactive - genuinely unused throughout this codebase, confirmed by grep before
    // the move (Distribution.BeneficiaryInactive, a distribution-owned code, is what Inventory's
    // own ConfirmDistribution actually raises). Moved unchanged - not this move's job to delete
    // dead code that predates it.
    public static readonly Error Inactive =
        Error.Conflict("Beneficiary.Inactive", "This beneficiary is inactive; new distributions are not permitted.");
}

internal static class NeedErrors
{
    public static readonly Error NotFound = Error.NotFound("Need.NotFound", "Need was not found.");
    public static readonly Error BeneficiaryNotFound = Error.BadRequest("Need.BeneficiaryNotFound", "Beneficiary was not found.");
    public static readonly Error ProductNotFound = Error.BadRequest("Need.ProductNotFound", "Product was not found.");
    public static readonly Error InvalidDateRange = Error.BadRequest("Need.InvalidDateRange", "End date must be on or after start date.");

    public static readonly Error Overlap = Error.Conflict(
        "Need.Overlap", "An active need already exists for this beneficiary and product with an overlapping date range.");

    public static readonly Error NotActive = Error.Conflict("Need.NotActive", "This need is not active.");
    public static readonly Error NotPaused = Error.Conflict("Need.NotPaused", "This need is not paused.");
    public static readonly Error AlreadyTerminal = Error.Conflict("Need.AlreadyTerminal", "This need is already Completed or Cancelled.");
}
