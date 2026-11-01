using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

/// <summary>The family (FAM-A2, plan §6) - one read shape for the list and the detail. BS-A2: 1..10 case types (Arabic
/// names, ordered by name) and an optional priority. FAM-A2 (coupled with the web release, like BS):
/// <list type="bullet">
/// <item>✗ <c>NationalId</c> and <c>DateOfBirth</c> are removed - they are the members' (<see cref="Head"/> carries the
/// head's national id);</item>
/// <item>✗ <c>HouseholdSize</c> is renamed <see cref="DeclaredHouseholdSize"/> (the declared size; the registered members
/// are <see cref="MembersCount"/>, active ones);</item>
/// <item><see cref="HasDisabledMember"/> is health data: null (absent from the JSON) without
/// <c>Inventory.Beneficiaries.Members.Health</c>;</item>
/// <item><see cref="MatchedMember"/> is set only by a list search that matched a member rather than the family itself.</item>
/// </list></summary>
public sealed record BeneficiarySummary(
    Guid Id, string BeneficiaryNumber, string FullNameAr, string? Phone, Guid SocialStatusId, int? DeclaredHouseholdSize,
    string? Address, string? Notes, bool IsActive, DateOnly RegisteredOn,
    IReadOnlyList<CaseTypeRef> CaseTypes, PriorityRef? Priority,
    FamilyHeadRef? Head, int MembersCount, IncomeStatusRef? IncomeStatus, decimal? MonthlyIncome, string? IncomeSources,
    MergedIntoRef? MergedInto, bool HasOrphans,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HasDisabledMember,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MatchedMemberRef? MatchedMember);

public sealed record CaseTypeRef(Guid Id, string NameAr);

public sealed record PriorityRef(Guid Id, string NameAr, int Rank, string ColorToken);

/// <summary>FAM-A2: the family's active head.</summary>
public sealed record FamilyHeadRef(Guid MemberId, string MemberNumber, string FullNameAr, string? NationalId);

public sealed record IncomeStatusRef(Guid Id, string NameAr);

/// <summary>FAM-A2 (plan §4.5): the family this one was merged into («مدمجة في BEN_x»).</summary>
public sealed record MergedIntoRef(Guid Id, string Number);

/// <summary>FAM-A2 (plan §6): the member a search matched (name, national id or <c>BEN_FAM_</c> number).</summary>
public sealed record MatchedMemberRef(Guid Id, string Number, string FullNameAr);

/// <summary>BS-A2: <see cref="CaseTypeId"/> matches a family holding that case type among its own (any match);
/// <see cref="PriorityId"/> filters by priority. FAM-A2 adds <see cref="IncomeStatusId"/>, <see cref="HasOrphans"/>,
/// <see cref="HasDisabledMember"/> (health data: needs the health permission, 403 otherwise) and
/// <see cref="EducationStatusId"/> (any active member). <see cref="Sort"/>: <c>priorityRank</c> (rank, no priority last,
/// then the number) or <c>membersCount</c> (most active members first, then the number); the default is the number.
/// <see cref="SearchText"/> matches the family name and number and ANY member's name, national id (normalised) or
/// <c>BEN_FAM_</c> number. FAM-A4: <see cref="MergedIntoId"/> lists the families merged into that one («أسر مدمجة» - they
/// are inactive, so pass <c>includeInactive</c>).</summary>
public sealed record GetBeneficiariesQuery(
    bool IncludeInactive, string? SearchText, int? Page = null, int? PageSize = null,
    Guid? CaseTypeId = null, Guid? PriorityId = null, string? Sort = null,
    Guid? IncomeStatusId = null, bool? HasOrphans = null, bool? HasDisabledMember = null, Guid? EducationStatusId = null,
    Guid? MergedIntoId = null) : IQuery<IReadOnlyList<BeneficiarySummary>>;

public sealed record GetBeneficiaryQuery(Guid Id) : IQuery<BeneficiarySummary>;

/// <summary>FAM-A2 (plan §4.1): a family is created WITH its head (required) and, optionally, other members - one
/// transaction; the <c>BEN_</c> and <c>BEN_FAM_</c> numbers are assigned together. The head's relation is «رب الأسرة»
/// whatever is sent. A structurally invalid national id is accepted (a warning, FR-BEN-005).</summary>
public sealed record CreateBeneficiaryCommand(
    string FullNameAr, string? Phone, Guid SocialStatusId, int? DeclaredHouseholdSize, string? Address, string? Notes,
    IReadOnlyList<Guid> CaseTypeIds, Guid? PriorityId, Guid? IncomeStatusId, decimal? MonthlyIncome, string? IncomeSources,
    FamilyMemberInput Head, IReadOnlyList<FamilyMemberInput>? Members) : ICommand<Guid>;

/// <summary>FAM-A2 (plan §4.1): the family-level fields only - members have their own endpoints.</summary>
public sealed record UpdateBeneficiaryCommand(
    Guid Id, string FullNameAr, string? Phone, Guid SocialStatusId, int? DeclaredHouseholdSize, string? Address, string? Notes,
    IReadOnlyList<Guid> CaseTypeIds, Guid? PriorityId, Guid? IncomeStatusId, decimal? MonthlyIncome, string? IncomeSources) : ICommand;

/// <summary>FR-BEN §19: an inactive beneficiary blocks new distributions absolutely, with no
/// override at the distribution screen (N7 enforces this against a real
/// <c>Beneficiary.IsActive</c> read, via <c>IBeneficiaryDirectory</c> since Phase 4).</summary>
public sealed record SetBeneficiaryActiveCommand(Guid Id, bool IsActive) : ICommand;

/// <summary>BS-A4: deletes an inactive beneficiary that nothing links to (409 otherwise) - one of the two owner-approved
/// BR-007 exceptions. The result is the stored paths of its attachments, whose files the endpoint deletes after
/// commit.</summary>
public sealed record DeleteBeneficiaryCommand(Guid Id) : ICommand<IReadOnlyList<string>>;
