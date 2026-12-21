using SharedKernel;

namespace Beneficiaries.Domain.Errors;

/// <summary>FAM-A2: the family-member codes. Every code has an entry in both resx files; the parameterized one is a
/// <c>{n}</c> template plus <see cref="Error.Args"/> (the RV6 rule).</summary>
internal static class BeneficiaryErrors
{
    public static readonly Error NotFound = Error.NotFound("FamilyMember.NotFound", "Family member was not found.");

    /// <summary>Plan §3.1 (O3): the national id belongs to someone already registered - in any family, whatever their
    /// status. Args (in order) are memberNumber, memberName, relationAr, familyNumber, familyName, headName; the same
    /// values travel as the <c>existingMember</c> extension so a client never parses the sentence.</summary>
    public static Error NationalIdTaken(
        string memberNumber, string memberName, string relationAr, string familyNumber, string familyName, string headName) =>
        Error.Conflict(
            "FamilyMember.NationalIdTaken",
            "This national ID is already registered to «{1}» ({2}) in family {3} - head of the family: {5}. To move them to this family, use «Move members».") with
        {
            Args = [memberNumber, memberName, relationAr, familyNumber, familyName, headName],
            Extensions = new Dictionary<string, object?>
            {
                // FC A1: `beneficiaryNumber` is the person's number under its new name; `memberNumber` stays beside it for
                // the FAM-era web (one release, like the route aliases).
                ["existingMember"] = new { beneficiaryNumber = memberNumber, memberNumber, memberName, relationAr, familyNumber, familyName, headName },
            },
        };

    public static readonly Error HeadMustBeReplaced = Error.Conflict(
        "FamilyMember.HeadMustBeReplaced", "The head of the family cannot leave or be recorded as deceased until another member is made head.");

    public static readonly Error EducationStatusNotFound = Error.BadRequest("FamilyMember.EducationStatusNotFound", "Education status was not found.");
    public static readonly Error WorkStatusNotFound = Error.BadRequest("FamilyMember.WorkStatusNotFound", "Work status was not found.");
    public static readonly Error HealthStatusNotFound = Error.BadRequest("FamilyMember.HealthStatusNotFound", "Health status was not found.");

    /// <summary>The head is made (and replaced) only by the head change (plan §4.3, A4) - never by adding or editing a member.</summary>
    public static readonly Error RelationHeadNotAllowed = Error.BadRequest(
        "FamilyMember.RelationHeadNotAllowed", "A member cannot be given the relation «head» here; use «Change the head».");

    /// <summary>FAM-A3 (plan §4.2): a member is deleted only for a data-entry mistake - never the head.</summary>
    public static readonly Error HeadCannotBeDeleted = Error.Conflict(
        "FamilyMember.HeadCannotBeDeleted", "The head of the family cannot be deleted; change the head first or record a status.");

    /// <summary>FAM-A3: a member something else names (a sponsorship) is not deleted - record a status instead. Args[0] is the
    /// Arabic usage list; the <c>usages</c> extension carries every probe's rows (the <c>Family.InUse</c> shape).</summary>
    public static Error InUse(string usageAr, IReadOnlyList<object> usages) =>
        Error.Conflict("FamilyMember.InUse", "The member is linked to other records ({0}); record a status instead.") with
        {
            Args = [usageAr],
            Extensions = new Dictionary<string, object?> { ["usages"] = usages },
        };

    /// <summary>FAM-A5 (F1): a member a live document names (a Draft, Active or Suspended sponsorship) can't be recorded
    /// Deceased or Left - suspend, complete or cancel it, or (a Draft) remove the member from it. Args[0] is the Arabic list («كفالات نشطة: 1 (SPN_000041)»);
    /// the <c>liveUsages</c> extension carries each kind with its document numbers.</summary>
    public static Error HasLiveSponsorship(string usageAr, IReadOnlyList<object> usages) =>
        Error.Conflict(
            "FamilyMember.HasLiveSponsorship",
            "The member is named by live sponsorships ({0}); suspend, complete or cancel the sponsorship, or remove the member from it if it is a draft.") with
        {
            Args = [usageAr],
            Extensions = new Dictionary<string, object?> { ["liveUsages"] = usages },
        };

    /// <summary>The same national id twice in one create request.</summary>
    public static readonly Error NationalIdRepeated = Error.BadRequest(
        "FamilyMember.NationalIdRepeated", "The same national ID is given to more than one member in this request.");

    /// <summary>FC A1 (ERD rule 3): the identity number is required for every new or edited person.</summary>
    public static readonly Error IdNumberRequired = Error.BadRequest(
        "Beneficiary.IdNumberRequired", "The ID number is required.");

    /// <summary>FC A1 (ERD rule 3): an Egyptian national id that fails; Args[0] names the failing part (Arabic).</summary>
    public static Error NationalIdInvalid(string partAr) =>
        Error.BadRequest("Beneficiary.NationalIdInvalid", "The national ID is invalid: {0}.") with { Args = [partAr] };

    /// <summary>FC A1: a passport or refugee card needs the date of birth (not in the future) and the gender typed.</summary>
    public static readonly Error IdentityFieldsRequired = Error.BadRequest(
        "Beneficiary.IdentityFieldsRequired", "For a passport or refugee card, the date of birth and the gender are required.");

    /// <summary>FC A1: a person registered before the identity rule; readable, but any edit must complete it.</summary>
    public static readonly Error IdentityIncomplete = Error.BadRequest(
        "Beneficiary.IdentityIncomplete", "Complete the identity data (ID type, a valid number, date of birth and gender) to save.");

    /// <summary>FC A1 (rule 12): only an Active person can be put on the waiting list.</summary>
    public static readonly Error NotActiveForWaiting = Error.Conflict(
        "Beneficiary.NotActiveForWaiting", "Only an active person can be put on the waiting list.");

    /// <summary>FC A1: a waiting reason is required when putting a person on the waiting list.</summary>
    public static readonly Error WaitingReasonRequired = Error.BadRequest(
        "Beneficiary.WaitingReasonRequired", "A reason is required to put the person on the waiting list.");

    /// <summary>FC-FIX-2 (Part C): the same error as <see cref="FamilyErrors.SocialStatusNotFound"/> (one code, one text).</summary>
    public static readonly Error SocialStatusNotFound = FamilyErrors.SocialStatusNotFound;

    /// <summary>A lookup newly given to a member must be active (one it already has may stay) - the BS-A2 rule.</summary>
    public static readonly Error LookupInactive = Error.Conflict("FamilyMember.LookupInactive", "This education, work or health status is inactive.");
}

/// <summary>FAM-A2: the family-level codes.</summary>
internal static partial class FamilyErrors
{
    /// <summary>FC A1 (rule 12): every family state but Active needs a reason.</summary>
    public static readonly Error StatusReasonRequired = Error.BadRequest(
        "Family.StatusReasonRequired", "A reason is required for this family status.");

    public static readonly Error StatusInvalid = Error.BadRequest(
        "Family.StatusInvalid", "Unknown family status (Active, Waiting, Suspended, Inactive).");

    public static readonly Error NoActiveHead = Error.Conflict("Family.NoActiveHead", "The family has no active head; it cannot be activated.");
    public static readonly Error IncomeStatusNotFound = Error.BadRequest("Beneficiary.IncomeStatusNotFound", "Income status was not found.");
    public static readonly Error IncomeStatusInactive = Error.Conflict("IncomeStatus.Inactive", "This income status is inactive.");

    // FAM-A4 (plan §4.3-4.5): restructuring.
    public static readonly Error SameFamily = Error.BadRequest("Family.SameFamily", "The target family is the same family.");
    public static readonly Error TargetInactive = Error.Conflict("Family.TargetInactive", "The target family is inactive.");
    public static readonly Error AlreadyMerged = Error.Conflict("Family.AlreadyMerged", "This family was merged into another family.");
    public static readonly Error MergedCannotActivate = Error.Conflict(
        "Family.MergedCannotActivate", "A family merged into another family cannot be activated.");
    public static readonly Error MembersInvalid = Error.BadRequest(
        "Family.MembersInvalid", "Every member must be an active member of this family, listed once.");
    public static readonly Error NewHeadInvalid = Error.Conflict(
        "Family.NewHeadInvalid", "The new head must be an active member of the family who is not already its head.");
    public static readonly Error RelationsIncomplete = Error.BadRequest(
        "Family.RelationsIncomplete", "Give exactly one relation for every affected member, relative to the new head.");
    public static readonly Error HeadMoveNeedsReplacement = Error.Conflict(
        "Family.HeadMoveNeedsReplacement", "The head is among the moved members; choose the source family's new head from the members who stay.");
    /// <summary>LR (owner review R1): a person holding lent units can't move to another family (a death never blocks).</summary>
    /// <summary>LR (R1); LR-FIX-1: Args = the people still holding lent units.</summary>
    public static Error HasOpenLendings(IEnumerable<string> names) => Error.Conflict(
        "Family.HasOpenLendings", "This person uses lent items; return them before moving the person.") with
    { Args = [string.Join("، ", names)] };

    /// <summary>NWF N2 (D24): Args = the people (or «الأسرة») whose Draft need waits on a Draft document.</summary>
    public static Error HasOpenNeedDocuments(IEnumerable<string> names) => Error.Conflict(
        "Family.HasOpenNeedDocuments", "A need waits on a Draft document; finish or cancel it before the move or merge.") with
    { Args = [string.Join("، ", names)] };

    public static Error HasOpenSponsorshipNeeds(IEnumerable<string> names) => Error.Conflict(
        "Family.HasOpenSponsorshipNeeds", "This person has a live sponsorship need; end it before moving the person.") with
    { Args = [string.Join("، ", names)] };

    public static readonly Error MemberHasOpenLoan = Error.Conflict(
        "Family.MemberHasOpenLoan", "The head cannot move: the family has an open loan, and the borrower is the family.");
    public static readonly Error MergeOpenLoan = Error.Conflict(
        "Family.MergeOpenLoan", "The family has an open loan; it cannot be merged.");

    /// <summary>FAM-A0 R4: drafts that a merge would strand. Args[0] is the Arabic list; <c>blockers</c> carries every row.</summary>
    public static Error MergePendingDocuments(string blockersAr, IReadOnlyList<object> blockers) =>
        Error.Conflict("Family.MergePendingDocuments", "The family has pending documents ({0}); finish or cancel them first.") with
        {
            Args = [blockersAr],
            Extensions = new Dictionary<string, object?> { ["blockers"] = blockers },
        };

    /// <summary>Plan §6: disability is health data - filtering by it needs the health permission too.</summary>
    public static readonly Error HealthFilterForbidden = Error.Forbidden(
        "Family.HealthFilterForbidden", "Filtering by disability needs the members' health permission.");
}
