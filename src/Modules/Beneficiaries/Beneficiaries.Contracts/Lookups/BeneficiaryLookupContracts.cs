using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

public sealed record SocialStatusSummary(Guid Id, string NameAr, string? NameEn, bool IsActive);

public sealed record GetSocialStatusesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<SocialStatusSummary>>;

public sealed record CreateSocialStatusCommand(string NameAr, string? NameEn) : ICommand<Guid>;

public sealed record UpdateSocialStatusCommand(Guid Id, string NameAr, string? NameEn, bool IsActive) : ICommand;

public sealed record CaseTypeSummary(Guid Id, string NameAr, string? NameEn, bool IsActive);

public sealed record GetCaseTypesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<CaseTypeSummary>>;

public sealed record CreateCaseTypeCommand(string NameAr, string? NameEn) : ICommand<Guid>;

public sealed record UpdateCaseTypeCommand(Guid Id, string NameAr, string? NameEn, bool IsActive) : ICommand;

/// <summary>B1.2-2: role-safe echoes of <see cref="SocialStatusSummary"/>/<see cref="CaseTypeSummary"/>
/// for a beneficiary-registration screen gated <c>Inventory.Beneficiaries.View</c>, which should not
/// need <c>Settings.View</c> the way the admin CRUD lookups above do. Reuse
/// <see cref="GetSocialStatusesQuery"/>/<see cref="GetCaseTypesQuery"/> - no separate query or
/// handler exists for either narrower shape.</summary>
public sealed record SocialStatusLookupItem(Guid Id, string NameAr, bool IsActive);

public sealed record CaseTypeLookupItem(Guid Id, string NameAr, bool IsActive);
