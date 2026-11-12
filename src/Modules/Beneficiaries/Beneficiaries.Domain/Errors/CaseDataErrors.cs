using SharedKernel;

namespace Beneficiaries.Domain.Errors;

/// <summary>FC A2/A3: the case-study data, money, the needs tree and needs.</summary>
internal static class CaseDataErrors
{
    /// <summary>SPM: «+ بند كفالة» names a node that is not under an active root flagged «قابل للكفالة».</summary>
    public static readonly Error NeedNotSponsorable = Error.Conflict(
        "Need.NotSponsorable", "Choose a category under a need root marked sponsorable.");

    public static readonly Error LookupKindUnknown = Error.NotFound("CaseLookup.KindUnknown", "Unknown lookup list.");
    public static readonly Error LookupNotFound = Error.NotFound("CaseLookup.NotFound", "The list item was not found.");
    public static readonly Error LookupNameTaken = Error.Conflict("CaseLookup.NameTaken", "An item with this name already exists in this list.");
    public static readonly Error LookupParentRequired = Error.BadRequest("CaseLookup.ParentRequired", "Choose the parent item (governorate or centre).");
    public static readonly Error LookupParentNotFound = Error.BadRequest("CaseLookup.ParentNotFound", "The parent item was not found.");

    public static readonly Error GovernorateRequired = Error.BadRequest("Family.GovernorateRequired", "Choose the governorate.");
    public static readonly Error AddressNotFound = Error.BadRequest("Family.AddressNotFound", "The governorate, centre or village was not found.");
    public static readonly Error AddressChainInvalid = Error.BadRequest("Family.AddressChainInvalid", "The centre must belong to the governorate and the village to the centre.");
    public static readonly Error AddressInactive = Error.Conflict("Family.AddressInactive", "This governorate, centre or village is inactive.");

    public static readonly Error MoneyKindUnknown = Error.NotFound("FamilyMoney.KindUnknown", "Use incomes or expenses.");
    public static readonly Error MoneyTypeNotFound = Error.BadRequest("FamilyMoney.TypeNotFound", "The income or expense type was not found.");
    public static readonly Error MoneyTypeInactive = Error.Conflict("FamilyMoney.TypeInactive", "This income or expense type is inactive.");
    public static readonly Error MoneyBeneficiaryNotInFamily = Error.BadRequest("FamilyMoney.BeneficiaryNotInFamily", "The person is not in this family.");
    public static readonly Error MoneyNeedLineNotInFamily = Error.BadRequest("FamilyMoney.NeedLineNotInFamily", "The need line is not in this family.");
    public static readonly Error MoneyLineDuplicate = Error.BadRequest("FamilyMoney.LineDuplicate", "The same type is entered twice for the same person and need line.");

    public static readonly Error EnumInvalid = Error.BadRequest("FamilyCaseData.ValueInvalid", "A value is not one of the allowed choices.");

    // A3: the needs tree.
    public static readonly Error CategoryNotFound = Error.NotFound("NeedCategory.NotFound", "The need category was not found.");
    public static readonly Error CategoryTooDeep = Error.BadRequest("NeedCategory.TooDeep", "The needs tree is at most three levels deep.");
    public static readonly Error CategoryNameTaken = Error.Conflict("NeedCategory.NameTaken", "A category with this name already exists under the same parent.");
    public static readonly Error CategoryRootRulesOnly = Error.BadRequest("NeedCategory.RootRulesOnly", "Target, sensitivity, minimum age and social status are set on a root only.");
    public static readonly Error CategoryTargetRequired = Error.BadRequest("NeedCategory.TargetRequired", "Choose whom the root's needs are for.");

    // A3: needs and lines.
    public static readonly Error NeedNotFound = Error.NotFound("Need.NotFound", "The need was not found.");
    public static readonly Error NeedLineNotFound = Error.NotFound("NeedLine.NotFound", "The need line was not found.");
    public static readonly Error NeedRootRequired = Error.BadRequest("Need.RootRequired", "Choose a root category of the needs tree.");
    public static readonly Error NeedCategoryNotSelectable = Error.BadRequest("Need.CategoryNotSelectable", "Choose a selectable item under the chosen root.");
    public static readonly Error NeedCategoryInactive = Error.Conflict("Need.CategoryInactive", "This need category is inactive.");
    public static readonly Error NeedTargetFamilyOnly = Error.BadRequest("Need.TargetFamilyOnly", "This need is for the whole family - do not choose a person.");
    public static readonly Error NeedTargetBeneficiaryOnly = Error.BadRequest("Need.TargetBeneficiaryOnly", "This need is for one person - choose the person.");
    public static readonly Error NeedBeneficiaryNotInFamily = Error.BadRequest("Need.BeneficiaryNotInFamily", "The person is not an active member of this family.");
    public static readonly Error NeedMinAge = Error.Conflict("Need.MinAge", "The person is younger than this need's minimum age.");
    public static readonly Error NeedSocialStatus = Error.Conflict("Need.SocialStatus", "The person's social status does not fit this need.");
    public static readonly Error NeedLineStatusInvalid = Error.BadRequest("NeedLine.StatusInvalid", "The status is not one of the allowed choices.");
    public static readonly Error NeedLineInUse = Error.Conflict("NeedLine.InUse", "This line has income, expense lines or documents tied to it - cancel it instead.");

    /// <summary>RVF (H5): another module's documents name the line (any status) - it can't be deleted; Args = «كفالات: SPN_…».</summary>
    public static Error NeedLineLinked(string usages) =>
        Error.Conflict("NeedLine.Linked", "Other documents point at this line ({0}) - cancel it instead of deleting it.") with { Args = [usages] };

    /// <summary>RVF (gap): a running sponsorship or lending names the line - it can't be closed yet; Args = the numbers.</summary>
    public static Error NeedLineHasLiveUsage(string usages) =>
        Error.Conflict("NeedLine.HasLiveUsage", "A running document points at this line ({0}) - end it first.") with { Args = [usages] };
    public static readonly Error NeedLineClosed = Error.Conflict("NeedLine.Closed", "A fulfilled or cancelled line cannot be edited - change its status first.");
    public static readonly Error DocumentTypeNotFound = Error.BadRequest("NeedDocument.TypeNotFound", "The document type was not found.");
    public static readonly Error DocumentDateInvalid = Error.BadRequest("NeedDocument.DateInvalid", "The document date is not a valid date.");
    public static readonly Error NeedHealthRequired = Error.Forbidden("Need.HealthRequired", "Medical (sensitive) needs need the members' health permission.");
    public static readonly Error NeedNoteRequired = Error.BadRequest("NeedLine.NoteRequired", "Write the reason (3 characters at least) for a waiting or cancelled line.");
    public static readonly Error NeedBeneficiaryNotWaitable = Error.Conflict("NeedLine.BeneficiaryNotWaitable", "This need has no active person to put on the waiting list.");
    public static readonly Error NeedDocumentNotFound = Error.NotFound("NeedDocument.NotFound", "The document was not found.");

    /// <summary>FC-FIX-2 (R-M1): a new line is Open or Waiting; Cancelled / Fulfilled come through the status change.</summary>
    public static readonly Error NeedLineMustStartOpen = Error.BadRequest("NeedLine.MustStartOpen", "A new line is open or waiting - cancel or fulfil it through its status afterwards.");

    /// <summary>FC-FIX-1: a line whose person died or left is not reopened.</summary>
    public static readonly Error NeedBeneficiaryNotActive = Error.Conflict("NeedLine.BeneficiaryNotActive", "This line's person is no longer an active member - it cannot be reopened.");

    /// <summary>FC-FIX-2 (ERD rule 7): a root that already has needs keeps its target, sensitivity, minimum age and social statuses.</summary>
    public static readonly Error CategoryRulesLocked = Error.Conflict("NeedCategory.RulesLocked", "This root already has needs - its rules (for whom, sensitive, minimum age, social statuses) can't change.");

    public static readonly Error NeedNotesTooLong = Error.BadRequest("Need.NotesTooLong", "The notes are too long.");
}

/// <summary>FC A4/A5: the family export.</summary>
internal static class ExportErrors
{
    public static readonly Error InvalidFormat = Error.BadRequest("Export.InvalidFormat", "Choose pdf or docx, and dossier or form.");
    public static readonly Error InvalidSections = Error.BadRequest("Export.InvalidSections", "Sections are numbers from 1 to 10, separated by commas.");
}
