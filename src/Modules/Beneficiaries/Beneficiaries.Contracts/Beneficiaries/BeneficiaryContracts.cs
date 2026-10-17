using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

/// <summary>BS-A2 (R6): <c>CaseTypeId</c> is REMOVED (the release is coupled with the web); a beneficiary has 1..10 case
/// types (<see cref="CaseTypes"/>, Arabic names, ordered by name) and an optional <see cref="Priority"/> (appended).</summary>
public sealed record BeneficiarySummary(
    Guid Id, string BeneficiaryNumber, string FullNameAr, string? NationalId,
    DateOnly? DateOfBirth, string? Phone, Guid SocialStatusId, int? HouseholdSize,
    string? Address, string? Notes, bool IsActive, DateOnly RegisteredOn,
    IReadOnlyList<CaseTypeRef> CaseTypes, PriorityRef? Priority);

public sealed record CaseTypeRef(Guid Id, string NameAr);

public sealed record PriorityRef(Guid Id, string NameAr, int Rank, string ColorToken);

/// <summary>BS-A2: <see cref="CaseTypeId"/> matches a beneficiary holding that case type among its own (any match);
/// <see cref="PriorityId"/> filters by priority; <see cref="Sort"/> <c>priorityRank</c> orders by the priority's rank (a
/// beneficiary with no priority last), then by number - the default order is the number.</summary>
public sealed record GetBeneficiariesQuery(
    bool IncludeInactive, string? SearchText, int? Page = null, int? PageSize = null,
    Guid? CaseTypeId = null, Guid? PriorityId = null, string? Sort = null) : IQuery<IReadOnlyList<BeneficiarySummary>>;

public sealed record GetBeneficiaryQuery(Guid Id) : IQuery<BeneficiarySummary>;

/// <summary>FR-BEN-005: a structurally invalid <see cref="NationalId"/> is accepted (a warning,
/// never a rejection) - the beneficiary is still created.</summary>
public sealed record CreateBeneficiaryCommand(
    string FullNameAr, string? NationalId, DateOnly? DateOfBirth, string? Phone,
    Guid SocialStatusId, int? HouseholdSize, string? Address, string? Notes,
    IReadOnlyList<Guid> CaseTypeIds, Guid? PriorityId) : ICommand<Guid>;

public sealed record UpdateBeneficiaryCommand(
    Guid Id, string FullNameAr, string? NationalId, DateOnly? DateOfBirth, string? Phone,
    Guid SocialStatusId, int? HouseholdSize, string? Address, string? Notes,
    IReadOnlyList<Guid> CaseTypeIds, Guid? PriorityId) : ICommand;

/// <summary>FR-BEN §19: an inactive beneficiary blocks new distributions absolutely, with no
/// override at the distribution screen (N7 enforces this against a real
/// <c>Beneficiary.IsActive</c> read, via <c>IBeneficiaryDirectory</c> since Phase 4).</summary>
public sealed record SetBeneficiaryActiveCommand(Guid Id, bool IsActive) : ICommand;

/// <summary>BS-A4: deletes an inactive beneficiary that nothing links to (409 otherwise) - one of the two owner-approved
/// BR-007 exceptions. The result is the stored paths of its attachments, whose files the endpoint deletes after
/// commit.</summary>
public sealed record DeleteBeneficiaryCommand(Guid Id) : ICommand<IReadOnlyList<string>>;
