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
/// <c>Inventory.Families.Members.Health</c>;</item>
/// <item><see cref="MatchedBeneficiary"/> is set only by a list search that matched a member rather than the family itself.</item>
/// </list></summary>
public sealed record FamilySummary(
    Guid Id, string FamilyNumber, string NameAr, string? Phone, int? DeclaredHouseholdSize,
    string? Address, string? Notes, bool IsActive, string Status, string StatusAr, DateOnly? StatusSince, string? StatusReason,
    DateOnly RegisteredOn, IReadOnlyList<CaseTypeRef> CaseTypes, PriorityRef? Priority,
    FamilyHeadRef? Head, int MembersCount, IncomeStatusRef? IncomeStatus, decimal? MonthlyIncome, string? IncomeSources,
    MergedIntoRef? MergedInto, bool HasOrphans, int WaitingBeneficiariesCount, int IncompleteIdentityCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HasDisabledMember,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MatchedBeneficiaryRef? MatchedBeneficiary,
    FamilyAddressRef StandardAddress, bool? BenefitsFromFoodBank, bool? HasRationCard, FamilyTotals Totals,
    string? ResearcherOpinion, string? ResearcherOpinionAr,
    int ActiveSponsorships = 0, int OpenLendingUnits = 0, int OverdueLendingUnits = 0,
    FamilyNextNeed? NextNeed = null, DateOnly? LastAidOn = null);

/// <summary>«ما تنتظره الآن»: the open need to look at first - the caller's turn before others', then the urgent, then the oldest.
/// <see cref="Turn"/> and <see cref="WaitsFor"/> are the needs page's own (<c>NeedTurnNames</c>), <see cref="Tags"/> and <see cref="Missing"/> the need's own read's
/// (<c>NeedDto</c>: why it waits). A hidden medical need is never it.</summary>
public sealed record FamilyNextNeed(
    Guid Id, string Number, string TitleAr, string Kind, string Turn, string? WaitsFor,
    IReadOnlyList<string>? Tags = null, IReadOnlyList<string>? Missing = null);

public sealed record CaseTypeRef(Guid Id, string NameAr);

public sealed record PriorityRef(Guid Id, string NameAr, int Rank, string ColorToken);

/// <summary>FAM-A2: the family's active head.</summary>
public sealed record FamilyHeadRef(
    Guid BeneficiaryId, string BeneficiaryNumber, string FullNameAr, string? NationalId, Guid? SocialStatusId, string? SocialStatusAr);

public sealed record IncomeStatusRef(Guid Id, string NameAr);

/// <summary>FAM-A2 (plan §4.5): the family this one was merged into («مدمجة في BEN_x»).</summary>
public sealed record MergedIntoRef(Guid Id, string Number);

/// <summary>FAM-A2 (plan §6): the member a search matched (name, national id or <c>BEN_FAM_</c> number).</summary>
public sealed record MatchedBeneficiaryRef(Guid Id, string Number, string FullNameAr);

/// <summary>BS-A2: <see cref="CaseTypeId"/> matches a family holding that case type among its own (any match);
/// <see cref="PriorityId"/> filters by priority. FAM-A2 adds <see cref="IncomeStatusId"/>, <see cref="HasOrphans"/>,
/// <see cref="HasDisabledMember"/> (health data: needs the health permission, 403 otherwise) and
/// <see cref="EducationStatusId"/> (any active member). <see cref="Sort"/>: <c>priorityRank</c> (rank, no priority last,
/// then the number) or <c>membersCount</c> (most active members first, then the number); the default is the number.
/// <see cref="SearchText"/> matches the family name and number and ANY member's name, national id (normalised) or
/// <c>BEN_FAM_</c> number. FAM-A4: <see cref="MergedIntoId"/> lists the families merged into that one («أسر مدمجة» - they
/// are inactive, so pass <c>includeInactive</c>). <see cref="FollowUp"/> («تحتاج متابعة»): a need waits for this caller, or the
/// researcher's opinion is <c>NeedsCompletion</c>. <see cref="OnWaitingList"/>: the family is Waiting, or one of its people is.
/// <see cref="WithNow"/> fills <see cref="FamilySummary.NextNeed"/> and
/// <see cref="FamilySummary.LastAidOn"/> (the family read always does).</summary>
public sealed record GetFamiliesQuery(
    bool IncludeInactive, string? SearchText, int? Page = null, int? PageSize = null,
    Guid? CaseTypeId = null, Guid? PriorityId = null, string? Sort = null,
    Guid? IncomeStatusId = null, bool? HasOrphans = null, bool? HasDisabledMember = null, Guid? EducationStatusId = null,
    Guid? MergedIntoId = null, string? Status = null, bool? MissingIdentity = null,
    Guid? GovernorateId = null, Guid? CenterId = null, Guid? VillageId = null, bool? NoStandardAddress = null,
    decimal? NetIncomeMin = null, decimal? NetIncomeMax = null, decimal? IncomePerCapitaMin = null, decimal? IncomePerCapitaMax = null,
    string? ResearcherOpinion = null, Guid? NeedRootId = null, Guid? NeedCategoryId = null, bool? HasOpenNeeds = null,
    bool? HasOpenMarriageNeed = null,
    IReadOnlyList<string>? Statuses = null, IReadOnlyList<Guid>? PriorityIds = null, IReadOnlyList<Guid>? GovernorateIds = null,
    IReadOnlyList<Guid>? CenterIds = null, IReadOnlyList<Guid>? VillageIds = null, IReadOnlyList<Guid>? CaseTypeIds = null,
    IReadOnlyList<string>? Sponsored = null, IReadOnlyList<string>? Needs = null, IReadOnlyList<string>? Income = null,
    IReadOnlyList<string>? Lending = null, bool FollowUp = false, bool OnWaitingList = false, bool WithNow = false)
    : IQuery<IReadOnlyList<FamilySummary>>;

/// <summary>RD2 (redesign v2, A2, P2/M3): the facet counts of the families list - <c>GET /api/families/facets</c> takes
/// EXACTLY the list's query string (one binder, one filter builder). Each group's counts apply every OTHER active filter
/// and the search, never the group's own (so ticking a value never zeroes its siblings). Groups (keys → values):
/// <c>status</c> (Active/Waiting/Suspended/Inactive), <c>priority</c>, <c>governorate</c>, <c>center</c> (only when exactly one
/// governorate is chosen), <c>village</c> (only when exactly one centre is chosen), <c>caseType</c> (ids), <c>sponsored</c>
/// (yes/no), <c>needs</c> (open/waiting), <c>income</c> (negativeNet/noIncome). Without <c>Members.Health</c> the needs and
/// income groups leave out sensitive-root needs, lines and the money lines tied to them (M4). <see cref="Total"/> is the
/// list's own total for the same query.</summary>
public sealed record GetFamilyFacetsQuery(GetFamiliesQuery Filter) : IQuery<FamilyFacets>;

public sealed record FamilyFacets(int Total, IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Facets);

public sealed record GetFamilyQuery(Guid Id) : IQuery<FamilySummary>;

/// <summary>FAM-A2 (plan §4.1): a family is created WITH its head (required) and, optionally, other members - one
/// transaction; the <c>BEN_</c> and <c>BEN_FAM_</c> numbers are assigned together. The head's relation is «رب الأسرة»
/// whatever is sent. A structurally invalid national id is accepted (a warning, FR-BEN-005).</summary>
public sealed record CreateFamilyCommand(
    string NameAr, string? Phone, int? DeclaredHouseholdSize, string? Address, string? Notes,
    IReadOnlyList<Guid> CaseTypeIds, Guid? PriorityId, Guid? IncomeStatusId, decimal? MonthlyIncome, string? IncomeSources,
    BeneficiaryInput Head, IReadOnlyList<BeneficiaryInput>? Members,
    Guid? GovernorateId = null, Guid? CenterId = null, Guid? VillageId = null, bool? BenefitsFromFoodBank = null,
    bool? HasRationCard = null, bool RequireGovernorate = false) : ICommand<Guid>;

/// <summary>FC A1 (ERD rule 1, R12): <c>POST /api/families {family, head, beneficiaries?}</c> - the family part and its head
/// in ONE request and ONE transaction (a head error rolls the family back). The head is «رب الأسرة» whatever is sent.</summary>
public sealed record RegisterFamilyRequest(FamilyInput Family, BeneficiaryInput Head, IReadOnlyList<BeneficiaryInput>? Beneficiaries);

/// <summary>FC A1: the family part of the registration and of an edit.</summary>
public sealed record FamilyInput(
    string NameAr, string? Phone, int? DeclaredHouseholdSize, string? Address, string? Notes,
    IReadOnlyList<Guid> CaseTypeIds, Guid? PriorityId, Guid? IncomeStatusId, decimal? MonthlyIncome, string? IncomeSources,
    Guid? GovernorateId = null, Guid? CenterId = null, Guid? VillageId = null, bool? BenefitsFromFoodBank = null, bool? HasRationCard = null);

/// <summary>The family-level fields only - people have their own endpoints. The social status is personal now (S1).</summary>
public sealed record UpdateFamilyCommand(
    Guid Id, string NameAr, string? Phone, int? DeclaredHouseholdSize, string? Address, string? Notes,
    IReadOnlyList<Guid> CaseTypeIds, Guid? PriorityId, Guid? IncomeStatusId, decimal? MonthlyIncome, string? IncomeSources,
    Guid? LegacyHeadSocialStatusId = null,
    Guid? GovernorateId = null, Guid? CenterId = null, Guid? VillageId = null, bool? BenefitsFromFoodBank = null,
    bool? HasRationCard = null, bool KeepCaseData = false) : ICommand;

/// <summary>FC A1 (ERD rule 12): <c>POST /api/families/{id}/status {status, reason}</c> - Active, Waiting, Suspended or
/// Inactive; the reason (3..300) is required for every state but Active. Inactive refuses new aid links; Suspended warns.</summary>
public sealed record ChangeFamilyStatusCommand(Guid Id, string Status, string? Reason) : ICommand;

/// <summary>The status request body.</summary>
public sealed record FamilyStatusRequest(string Status, string? Reason);

/// <summary>FR-BEN §19: an inactive beneficiary blocks new distributions absolutely, with no
/// override at the distribution screen (N7 enforces this against a real
/// <c>Family.IsActive</c> read, via <c>IFamilyDirectory</c> since Phase 4).</summary>
/// <summary>The FAM-era toggle, kept for the old alias route (<c>PUT /api/beneficiaries/{id}/active</c>): true = Active,
/// false = Inactive (with a fixed reason).</summary>
public sealed record SetFamilyActiveCommand(Guid Id, bool IsActive) : ICommand;

/// <summary>BS-A4: deletes an inactive beneficiary that nothing links to (409 otherwise) - one of the two owner-approved
/// BR-007 exceptions. The result is the stored paths of its attachments, whose files the endpoint deletes after
/// commit.</summary>
public sealed record DeleteFamilyCommand(Guid Id) : ICommand<IReadOnlyList<string>>;
