using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

/// <summary>FAM-A2 (plan §2.2, §4.2): one member to add or edit. <see cref="Relation"/> is the enum name
/// (<c>Head, Husband, Wife, Son, Daughter, Father, Mother, Brother, Sister, Grandson, Granddaughter, Other</c>) relative to
/// the CURRENT head; <c>Other</c> needs <see cref="RelationOther"/>. <see cref="Gender"/> is <c>Male</c>/<c>Female</c>,
/// required. The national id is stored normalised; a malformed one is a warning, never a rejection. The three health fields
/// are applied only with <c>Inventory.Beneficiaries.Members.Health</c> - without it they are ignored (the stored values
/// stay).</summary>
public sealed record FamilyMemberInput(
    string FullNameAr, string Relation, string? RelationOther, string? Gender, string? NationalId, DateOnly? DateOfBirth,
    string? Phone, bool IsOrphan, Guid? EducationStatusId, string? EducationDetail, Guid? WorkStatusId, string? Occupation,
    Guid? HealthStatusId, bool? HasDisability, string? HealthNotes, string? Notes);

public sealed record LookupRef(Guid Id, string NameAr);

/// <summary>FAM-A2 (plan §6): a member, everything in plan §2.2. <see cref="NationalIdValid"/> is FR-BEN-005's warning
/// (the id doesn't parse); <see cref="Age"/> is whole years at today. The health fields are present only for a caller
/// holding <c>Inventory.Beneficiaries.Members.Health</c> - otherwise null and absent from the JSON.</summary>
public sealed record FamilyMemberDto(
    Guid Id, Guid FamilyId, string MemberNumber, string FullNameAr, string Relation, string RelationAr, string? RelationOther,
    bool IsHead, string? Gender, string? NationalId, bool NationalIdValid, DateOnly? DateOfBirth, int? Age, string? Phone,
    bool IsOrphan, LookupRef? EducationStatus, string? EducationDetail, LookupRef? WorkStatus, string? Occupation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LookupRef? HealthStatus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HasDisability,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? HealthNotes,
    string Status, string StatusAr, DateOnly? StatusDate, string? StatusReason, string? Notes);

/// <summary>The family's members: active first (head first, then orphans, then by number), then the others.</summary>
public sealed record GetFamilyMembersQuery(Guid FamilyId) : IQuery<IReadOnlyList<FamilyMemberDto>>;

public sealed record AddFamilyMemberCommand(Guid FamilyId, FamilyMemberInput Member) : ICommand<Guid>;

/// <summary>The head's relation stays «رب الأسرة» here; the head changes only through <c>POST /head</c> (A4).</summary>
public sealed record UpdateFamilyMemberCommand(Guid FamilyId, Guid MemberId, FamilyMemberInput Member) : ICommand;

/// <summary>Plan §4.2: <see cref="Status"/> is <c>Active</c>, <c>Deceased</c> or <c>Left</c>, with a date and a reason
/// (3..500); <see cref="ReasonKind"/> (the plan §2.4 enum name, optional - <c>Death</c> for Deceased, <c>Other</c>
/// otherwise) goes on the family's history event. A deceased or departed HEAD must be replaced first (409
/// <c>FamilyMember.HeadMustBeReplaced</c>). FAM-A5: Deceased/Left while a live sponsorship names the member is 409
/// <c>FamilyMember.HasLiveSponsorship</c>; Active on a merged family is 409 <c>Family.AlreadyMerged</c>.</summary>
public sealed record ChangeFamilyMemberStatusCommand(
    Guid FamilyId, Guid MemberId, string Status, DateOnly? Date, string Reason, string? ReasonKind) : ICommand;

/// <summary>FAM-A3 (plan §4.2): deletes a member entered by mistake - only a non-head that nothing links to (every
/// <see cref="IFamilyMemberUsageProbe"/> counts zero; otherwise record a status). A Delete audit row with a snapshot. Gated <c>Inventory.Beneficiaries.Delete</c> (FAM-A5/F3).</summary>
public sealed record DeleteFamilyMemberCommand(Guid FamilyId, Guid MemberId) : ICommand;
