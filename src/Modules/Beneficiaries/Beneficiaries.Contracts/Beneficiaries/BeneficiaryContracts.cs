using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

public sealed record BeneficiarySummary(
    Guid Id, string BeneficiaryNumber, string FullNameAr, string? FullNameEn, string? NationalId,
    DateOnly? DateOfBirth, string? Phone, Guid SocialStatusId, Guid CaseTypeId, int? HouseholdSize,
    string? Address, string? Notes, bool IsActive, DateOnly RegisteredOn);

public sealed record GetBeneficiariesQuery(bool IncludeInactive, string? SearchText, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<BeneficiarySummary>>;

public sealed record GetBeneficiaryQuery(Guid Id) : IQuery<BeneficiarySummary>;

/// <summary>FR-BEN-005: a structurally invalid <see cref="NationalId"/> is accepted (a warning,
/// never a rejection) - the beneficiary is still created.</summary>
public sealed record CreateBeneficiaryCommand(
    string FullNameAr, string? FullNameEn, string? NationalId, DateOnly? DateOfBirth, string? Phone,
    Guid SocialStatusId, Guid CaseTypeId, int? HouseholdSize, string? Address, string? Notes) : ICommand<Guid>;

public sealed record UpdateBeneficiaryCommand(
    Guid Id, string FullNameAr, string? FullNameEn, string? NationalId, DateOnly? DateOfBirth, string? Phone,
    Guid SocialStatusId, Guid CaseTypeId, int? HouseholdSize, string? Address, string? Notes) : ICommand;

/// <summary>FR-BEN §19: an inactive beneficiary blocks new distributions absolutely, with no
/// override at the distribution screen (N7 enforces this against a real
/// <c>Beneficiary.IsActive</c> read, via <c>IBeneficiaryDirectory</c> since Phase 4).</summary>
public sealed record SetBeneficiaryActiveCommand(Guid Id, bool IsActive) : ICommand;
