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

    // BS-A3: attachments.
    public static readonly Error AttachmentNotFound = Error.NotFound("Beneficiary.AttachmentNotFound", "Attachment was not found.");
    public static readonly Error AttachmentLimit =
        Error.Conflict("Beneficiary.AttachmentLimit", "This beneficiary already has the maximum number of attachments (50).");
    public static readonly Error AttachmentTypeNotAllowed = Error.BadRequest(
        "Beneficiary.AttachmentTypeNotAllowed", "Only jpg, jpeg, png, webp, pdf, doc, docx, xls or xlsx files are accepted.");
    public static readonly Error AttachmentContentMismatch =
        Error.BadRequest("Beneficiary.AttachmentContentMismatch", "The file's content does not match its extension.");
    public static readonly Error AttachmentTooLarge = new("Beneficiary.AttachmentTooLarge", "The file is larger than 10 MB.", 413);
    public static readonly Error AttachmentFileRequired = Error.BadRequest("Beneficiary.AttachmentFileRequired", "Choose a file to upload.");
    public static readonly Error AttachmentFileMissing = Error.NotFound("Beneficiary.AttachmentFileMissing", "The attachment's file was not found.");

    // BS-A4: delete.
    public static readonly Error ActiveCannotDelete =
        Error.Conflict("Beneficiary.Active", "Deactivate the beneficiary before deleting it.");

    /// <summary>BS-A4: Args[0] is the Arabic usage list («كفالات: 2، توزيعات: 5»); the problem's <c>usages</c> extension
    /// carries every probe's rows.</summary>
    public static Error InUse(string usageAr, IReadOnlyList<object> usages) =>
        Error.Conflict("Beneficiary.InUse", "The beneficiary is linked to other records ({0}).") with
        {
            Args = [usageAr],
            Extensions = new Dictionary<string, object?> { ["usages"] = usages },
        };

    // Beneficiary.Inactive - genuinely unused throughout this codebase, confirmed by grep before
    // the move (Distribution.BeneficiaryInactive, a distribution-owned code, is what Inventory's
    // own ConfirmDistribution actually raises). Moved unchanged - not this move's job to delete
    // dead code that predates it.
    public static readonly Error Inactive =
        Error.Conflict("Beneficiary.Inactive", "This beneficiary is inactive; new distributions are not permitted.");
}

