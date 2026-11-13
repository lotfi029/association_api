using SharedKernel;

namespace Beneficiaries.Domain.Errors;

/// <summary>FC-FIX-2 (Part A): the domain never throws - a broken argument comes back as one of these. The commands'
/// validators check the same things first, so an API caller normally never sees them; they exist so a missed validator is
/// a 400 with a code, never a 500.</summary>
internal static class DomainErrors
{
    public static readonly Error NameRequired = Error.BadRequest("Domain.NameRequired", "A name is required.");
    public static readonly Error IdRequired = Error.BadRequest("Domain.IdRequired", "A required id is missing.");
    public static readonly Error NumberRequired = Error.BadRequest("Domain.NumberRequired", "A number is required.");
    public static readonly Error ValueOutOfRange = Error.BadRequest("Domain.ValueOutOfRange", "A value is out of its allowed range."); // RVF: the shared DR code

    public static readonly Error IncomeNegative = Error.BadRequest("Family.IncomeNegative", "The monthly income cannot be negative.");
    public static readonly Error AmountNegative = Error.BadRequest("FamilyMoney.AmountNegative", "An amount cannot be negative.");
    public static readonly Error CategoryCostNegative = Error.BadRequest("NeedCategory.UnitCostNegative", "The default unit cost cannot be negative.");
    public static readonly Error LineQuantityInvalid = Error.BadRequest("NeedLine.QuantityInvalid", "The quantity must be greater than zero.");
    public static readonly Error LineUnitCostNegative = Error.BadRequest("NeedLine.UnitCostNegative", "The unit cost cannot be negative.");

    public static readonly Error AttachmentTitleRequired = Error.BadRequest("Attachment.TitleRequired", "A title is required.");
    public static readonly Error AttachmentFileRequired = Error.BadRequest("Attachment.FileRequired", "The file name, type, path and hash are required.");
    public static readonly Error EventReasonRequired = Error.BadRequest("FamilyEvent.ReasonRequired", "A reason is required.");
    public static readonly Error EventPayloadRequired = Error.BadRequest("FamilyEvent.PayloadRequired", "The event details are required.");
    public static readonly Error PriorityColorRequired = Error.BadRequest("Priority.ColorRequired", "A colour is required.");

    /// <summary>The one blank-text check every factory and mutator uses.</summary>
    public static bool Blank(string? value) => string.IsNullOrWhiteSpace(value);
}
