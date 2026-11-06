using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

/// <summary>FAM-A2 (plan §2.2, §4.2): one member to add or edit. <see cref="Relation"/> is the enum name
/// (<c>Head, Husband, Wife, Son, Daughter, Father, Mother, Brother, Sister, Grandson, Granddaughter, Other</c>) relative to
/// the CURRENT head; <c>Other</c> needs <see cref="RelationOther"/>. <see cref="Gender"/> is <c>Male</c>/<c>Female</c>,
/// required. The national id is stored normalised; a malformed one is a warning, never a rejection. The three health fields
/// are applied only with <c>Inventory.Families.Members.Health</c> - without it they are ignored (the stored values
/// stay).</summary>
public sealed record BeneficiaryInput(
    string FullNameAr, string Relation, string? RelationOther, string? Gender, string? NationalId, DateOnly? DateOfBirth,
    string? Phone, bool IsOrphan, Guid? EducationStatusId, string? EducationDetail, Guid? WorkStatusId, string? Occupation,
    Guid? HealthStatusId, bool? HasDisability, string? HealthNotes, string? Notes,
    string? IdType = null, string? Nickname = null, Guid? SocialStatusId = null);

public sealed record LookupRef(Guid Id, string NameAr);

/// <summary>FAM-A2 (plan §6): a member, everything in plan §2.2. <see cref="NationalIdValid"/> is FR-BEN-005's warning
/// (the id doesn't parse); <see cref="Age"/> is whole years at today. The health fields are present only for a caller
/// holding <c>Inventory.Families.Members.Health</c> - otherwise null and absent from the JSON.</summary>
public sealed record BeneficiaryDto(
    Guid Id, Guid FamilyId, string BeneficiaryNumber, string FullNameAr, string? Nickname, string Relation, string RelationAr,
    string? RelationOther, bool IsHead, string IdType, string IdTypeAr, string? NationalId, bool IdentityComplete,
    string? Gender, DateOnly? DateOfBirth, int? AgeYears, LookupRef? SocialStatus, string? Phone, bool IsOrphan,
    LookupRef? EducationStatus, string? EducationDetail, LookupRef? WorkStatus, string? Occupation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LookupRef? HealthStatus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HasDisability,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? HealthNotes,
    string Status, string StatusAr, DateOnly? StatusDate, string? StatusReason,
    bool IsWaiting, DateOnly? WaitingSince, string? WaitingReason, string? Notes, DateOnly RegisteredOn);

/// <summary>The family's members: active first (head first, then orphans, then by number), then the others.</summary>
public sealed record GetBeneficiariesQuery(Guid FamilyId) : IQuery<IReadOnlyList<BeneficiaryDto>>;

public sealed record AddBeneficiaryCommand(Guid FamilyId, BeneficiaryInput Member) : ICommand<Guid>;

/// <summary>The head's relation stays «رب الأسرة» here; the head changes only through <c>POST /head</c> (A4).</summary>
public sealed record UpdateBeneficiaryCommand(Guid FamilyId, Guid BeneficiaryId, BeneficiaryInput Member) : ICommand;

/// <summary>Plan §4.2: <see cref="Status"/> is <c>Active</c>, <c>Deceased</c> or <c>Left</c>, with a date and a reason
/// (3..500); <see cref="ReasonKind"/> (the plan §2.4 enum name, optional - <c>Death</c> for Deceased, <c>Other</c>
/// otherwise) goes on the family's history event. A deceased or departed HEAD must be replaced first (409
/// <c>Beneficiary.HeadMustBeReplaced</c>). FAM-A5: Deceased/Left while a live sponsorship names the member is 409
/// <c>Beneficiary.HasLiveSponsorship</c>; Active on a merged family is 409 <c>Family.AlreadyMerged</c>.</summary>
public sealed record ChangeBeneficiaryStatusCommand(
    Guid FamilyId, Guid BeneficiaryId, string Status, DateOnly? Date, string Reason, string? ReasonKind) : ICommand<IReadOnlyList<string>>;

/// <summary>FAM-A3 (plan §4.2): deletes a member entered by mistake - only a non-head that nothing links to (every
/// <see cref="IBeneficiaryUsageProbe"/> counts zero; otherwise record a status). A Delete audit row with a snapshot. Gated <c>Inventory.Families.Delete</c> (FAM-A5/F3).</summary>
public sealed record DeleteBeneficiaryCommand(Guid FamilyId, Guid BeneficiaryId) : ICommand;

/// <summary>FC A1 (ERD rule 12, R7): <c>POST /api/families/{familyId}/beneficiaries/{id}/waiting {isWaiting, reason}</c> -
/// set or clear the person's waiting flag; only an Active person waits, and setting it needs a reason (3..300).</summary>
public sealed record SetBeneficiaryWaitingCommand(Guid FamilyId, Guid BeneficiaryId, bool IsWaiting, string? Reason) : ICommand;

public sealed record WaitingRequest(bool IsWaiting, string? Reason);

/// <summary>FC A1: one person by id (any status), with the family number for a direct link.</summary>
public sealed record GetBeneficiaryQuery(Guid FamilyId, Guid BeneficiaryId) : IQuery<BeneficiaryDto>;
