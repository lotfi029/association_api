using SharedKernel;

namespace Beneficiaries.Domain.Errors;

internal static class BeneficiaryErrors
{
    public static readonly Error NotFound = Error.NotFound("Beneficiary.NotFound", "Beneficiary was not found.");

    public static readonly Error NationalIdTaken =
        Error.Conflict("Beneficiary.NationalIdTaken", "This national ID is already in use by another active beneficiary.");

    public static readonly Error SocialStatusNotFound = Error.BadRequest("Beneficiary.SocialStatusNotFound", "Social status was not found.");

    public static readonly Error CaseTypeNotFound = Error.BadRequest("Beneficiary.CaseTypeNotFound", "Case type was not found.");

    // BS-A2: a case type or a priority newly given to a beneficiary must be active (one it already has may stay).
    public static readonly Error CaseTypeInactive = Error.Conflict("CaseType.Inactive", "This case type is inactive.");
    public static readonly Error PriorityNotFound = Error.BadRequest("Beneficiary.PriorityNotFound", "Priority was not found.");
    public static readonly Error PriorityInactive = Error.Conflict("Priority.Inactive", "This priority is inactive.");

    // Beneficiary.Inactive - genuinely unused throughout this codebase, confirmed by grep before
    // the move (Distribution.BeneficiaryInactive, a distribution-owned code, is what Inventory's
    // own ConfirmDistribution actually raises). Moved unchanged - not this move's job to delete
    // dead code that predates it.
    public static readonly Error Inactive =
        Error.Conflict("Beneficiary.Inactive", "This beneficiary is inactive; new distributions are not permitted.");
}

