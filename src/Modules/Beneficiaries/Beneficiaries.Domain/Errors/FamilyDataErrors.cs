using SharedKernel;

namespace Beneficiaries.Domain.Errors;

/// <summary>The FAMILY's codes. FC-FIX-2 (Part C): they keep their pre-rename strings (<c>Beneficiary.*</c> = the family,
/// from before release 1), as <see cref="BeneficiaryErrors"/> keeps <c>FamilyMember.*</c> for a person - an error code is a
/// resx key and a client contract, so the A1 rename changed the type names, never the codes.</summary>
internal static partial class FamilyErrors
{
    public static readonly Error NotFound = Error.NotFound("Beneficiary.NotFound", "Beneficiary was not found.");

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
}

