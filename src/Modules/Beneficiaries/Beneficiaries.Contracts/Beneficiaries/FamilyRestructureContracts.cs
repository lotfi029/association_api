using System.Text.Json;
using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

/// <summary>FAM-A4 (plan §3.3): a member's relation to the (new) head - the <c>BeneficiaryInput.Relation</c> enum names,
/// never <c>Head</c>; <c>Other</c> needs <see cref="RelationOther"/>.</summary>
public sealed record RelationInput(Guid BeneficiaryId, string Relation, string? RelationOther);

/// <summary>
/// FAM-A4 (plan §4.3) «تغيير رب الأسرة» - one call. <see cref="NewHeadMemberId"/> is an active member (not the head).
/// <see cref="OldHeadStatus"/>: <c>StaysMember</c>, <c>Deceased</c> or <c>Left</c>. <see cref="Relations"/> re-sets EVERY
/// active member except the new head - the old head included - relative to the new head (rule 3). <see cref="ReasonKind"/>
/// is the plan §2.4 enum name, <see cref="ReasonText"/> 3..500. <see cref="UpdateFamilyName"/> renames the family to the
/// new head's name. <see cref="StatusDate"/> (default today) dates a deceased or departed old head.
/// </summary>
public sealed record ChangeFamilyHeadCommand(
    Guid FamilyId, Guid NewHeadMemberId, string OldHeadStatus, string ReasonKind, string ReasonText,
    IReadOnlyList<RelationInput> Relations, bool UpdateFamilyName, DateOnly? StatusDate) : ICommand<IReadOnlyList<string>>;

/// <summary>FAM-A4 (plan §4.4): the general fields of the family a split creates; <see cref="HeadMemberId"/> is one of the
/// moved members.</summary>
public sealed record NewFamilyInput(
    string NameAr, string? Phone, int? DeclaredHouseholdSize, string? Address, string? Notes,
    IReadOnlyList<Guid> CaseTypeIds, Guid? PriorityId, Guid? IncomeStatusId, decimal? MonthlyIncome, string? IncomeSources, Guid HeadMemberId,
    Guid? GovernorateId = null, Guid? CenterId = null, Guid? VillageId = null);

/// <summary>Exactly one of <see cref="ExistingFamilyId"/> (a move) or <see cref="NewFamily"/> (a split).</summary>
public sealed record MoveTargetInput(Guid? ExistingFamilyId, NewFamilyInput? NewFamily);

/// <summary>
/// FAM-A4 (plan §4.4) «نقل أفراد» / «فصل أفراد في أسرة جديدة». <see cref="BeneficiaryIds"/> are active members of the source;
/// they keep their <c>BEN_FAM_</c> numbers. <see cref="Relations"/>: every moved member except a split's new head, relative
/// to the target's head. Moving the source's head needs <see cref="SourceNewHeadId"/> (an active member who stays) and
/// <see cref="SourceRelations"/> for every other remaining active member (409 <c>Family.HeadMoveNeedsReplacement</c>
/// otherwise). No sponsorship follows a moved member (REVIEW-2026-12 M1): the sponsorship engine refuses the move while one has a live need.
/// </summary>
public sealed record MoveBeneficiariesCommand(
    Guid FamilyId, IReadOnlyList<Guid> BeneficiaryIds, MoveTargetInput Target, IReadOnlyList<RelationInput> Relations,
    Guid? SourceNewHeadId, IReadOnlyList<RelationInput>? SourceRelations, string ReasonKind, string ReasonText) : ICommand<MoveResult>;

public sealed record MoveResult(Guid TargetFamilyId, string TargetFamilyNumber);

/// <summary>
/// FAM-A4 (plan §4.5) «دمج في أسرة أخرى». Every active member of the source (<see cref="FamilyId"/>) moves into
/// <see cref="IntoFamilyId"/> (its head becomes an ordinary member); <see cref="Relations"/> covers every one of them,
/// relative to the target's head. The source is never deleted: it becomes inactive with <c>MergedIntoId</c>, and its
/// history stays on it. Refused while the source has an open loan (409 <c>Family.MergeOpenLoan</c>) or pending documents
/// anywhere (409 <c>Family.MergePendingDocuments</c>, with the list).
/// </summary>
public sealed record MergeFamilyCommand(
    Guid FamilyId, Guid IntoFamilyId, IReadOnlyList<RelationInput> Relations, string ReasonKind, string ReasonText) : ICommand;

/// <summary>FAM-A4 (plan §4.5): what would block merging the family, without merging - the wizard's "check" step.</summary>
public sealed record GetFamilyRestructureBlockersQuery(Guid FamilyId) : IQuery<IReadOnlyList<FamilyRestructureBlocker>>;

/// <summary>FAM-A4 (plan §2.4) «سجل الأسرة»: a family's events, newest first. <see cref="Payload"/> is the stored jsonb.</summary>
public sealed record FamilyEventDto(
    Guid Id, string Kind, string KindAr, string ReasonKind, string ReasonAr, string ReasonText, JsonElement Payload,
    Guid? ActorId, string? ActorNameAr, DateTime AtUtc, string Category = "structure", string CategoryAr = "الهيكل");

public sealed record GetFamilyEventsQuery(Guid FamilyId) : IQuery<IReadOnlyList<FamilyEventDto>>;

/// <summary>FAM-A4 (FAM-A0 R4): one kind of row in one module that blocks a merge. <see cref="Code"/>: <c>openLoan</c>,
/// <c>pendingPayee</c>, <c>draftDistribution</c>, <c>draftReturn</c>, <c>draftMealLine</c>.</summary>
public sealed record FamilyRestructureBlocker(string Code, string ModuleAr, string KindAr, int Count);

/// <summary>FC-FIX-2 (Part C): the blocker codes the Beneficiaries module itself acts on (a probe in another module sets
/// them; a restructure reads them) - one constant, never a bare string on either side.</summary>
public static class FamilyRestructureBlockerCodes
{
    public const string OpenLoan = "openLoan";

    /// <summary>LR (owner review R1): a moved person still holds lent units (Inventory) - the move is refused.</summary>
    public const string OpenLending = "openLending";

    /// <summary>LR (R6): a Draft lending would be stranded on the merged family - the merge is refused.</summary>
    public const string DraftLending = "draftLending";

    /// <summary>SPN: a moved person has a live sponsorship need of his own (it stays on the family it was recorded on) - the
    /// move is refused until the need is ended.</summary>
    public const string OpenSponsorshipNeed = "openSponsorshipNeed";

    /// <summary>NWF (D24): a need of the family or of a moved person waits on a Draft document in Inventory or Finance - the
    /// move or merge is refused (<c>Family.HasOpenNeedDocuments</c>) until that document is finished or cancelled.</summary>
    public const string OpenNeedDocument = "openNeedDocument";
}

/// <summary>
/// FAM-A4 (FAM-A0 R4/§6): a module whose rows would be stranded by a merge registers one of these (scoped, many) - after
/// a merge the source family is inactive, so <c>FamilyLinkGuard</c> refuses new links to it and its drafts could
/// never be confirmed. Finance: open loans (status 1-4, through <c>Borrower.FamilyId</c>) and pending payee documents
/// (Draft, PendingApproval); Inventory: Draft distributions and returns; Kitchen: meal-distribution lines of a Draft
/// header. Read only, org-wide, counts only - never a cross-module write. Only counts above zero are returned.
/// </summary>
public interface IFamilyRestructureBlockerProbe
{
    Task<IReadOnlyList<FamilyRestructureBlocker>> CountAsync(Guid familyId, CancellationToken ct = default);

    /// <summary>LR (owner review R1): what blocks moving THESE people out of the family (Inventory: open lending lines naming
    /// them, code <c>openLending</c>). Default: nothing - a module whose rows don't name people needs no override.</summary>
    Task<IReadOnlyList<FamilyRestructureBlocker>> CountForMembersAsync(
        Guid familyId, IReadOnlyCollection<Guid> memberIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<FamilyRestructureBlocker>>([]);
}
