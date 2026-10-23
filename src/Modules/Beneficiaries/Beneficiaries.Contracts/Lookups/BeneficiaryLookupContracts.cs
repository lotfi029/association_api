using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

public sealed record SocialStatusSummary(Guid Id, string NameAr, bool IsActive);

public sealed record GetSocialStatusesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<SocialStatusSummary>>;

public sealed record CreateSocialStatusCommand(string NameAr) : ICommand<Guid>;

public sealed record UpdateSocialStatusCommand(Guid Id, string NameAr, bool IsActive) : ICommand;

public sealed record CaseTypeSummary(Guid Id, string NameAr, bool IsActive);

public sealed record GetCaseTypesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<CaseTypeSummary>>;

public sealed record CreateCaseTypeCommand(string NameAr) : ICommand<Guid>;

public sealed record UpdateCaseTypeCommand(Guid Id, string NameAr, bool IsActive) : ICommand;

/// <summary>B1.2-2: role-safe echoes of <see cref="SocialStatusSummary"/>/<see cref="CaseTypeSummary"/>
/// for a beneficiary-registration screen gated <c>Inventory.Beneficiaries.View</c>, which should not
/// need <c>Settings.View</c> the way the admin CRUD lookups above do. Reuse
/// <see cref="GetSocialStatusesQuery"/>/<see cref="GetCaseTypesQuery"/> - no separate query or
/// handler exists for either narrower shape.</summary>
public sealed record SocialStatusLookupItem(Guid Id, string NameAr, bool IsActive);

public sealed record CaseTypeLookupItem(Guid Id, string NameAr, bool IsActive);

/// <summary>BS-A2 (change #7): the admin-managed priority list (<c>Settings.View</c>/<c>Settings.Update</c>, like case types).
/// <see cref="PrioritySummary.Rank"/> is unique (1 = most urgent); <see cref="PrioritySummary.ColorToken"/> is a design-token
/// name. Deactivate through <c>IsActive</c> on update, never delete.</summary>
public sealed record PrioritySummary(Guid Id, string NameAr, int Rank, string ColorToken, bool IsActive);

public sealed record GetPrioritiesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<PrioritySummary>>;

public sealed record CreatePriorityCommand(string NameAr, int Rank, string ColorToken) : ICommand<Guid>;

public sealed record UpdatePriorityCommand(Guid Id, string NameAr, int Rank, string ColorToken, bool IsActive) : ICommand;

/// <summary>BS-A2: the role-safe picker echo of <see cref="PrioritySummary"/> (<c>Inventory.Beneficiaries.View</c>).</summary>
public sealed record PriorityLookupItem(Guid Id, string NameAr, int Rank, string ColorToken, bool IsActive);

// FAM-A2 (plan §2.3): the member and family lookups - the SocialStatus shape, managed in Settings.

public sealed record EducationStatusSummary(Guid Id, string NameAr, bool IsActive);

public sealed record GetEducationStatusesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<EducationStatusSummary>>;

public sealed record CreateEducationStatusCommand(string NameAr) : ICommand<Guid>;

public sealed record UpdateEducationStatusCommand(Guid Id, string NameAr, bool IsActive) : ICommand;

public sealed record EducationStatusLookupItem(Guid Id, string NameAr, bool IsActive);

public sealed record WorkStatusSummary(Guid Id, string NameAr, bool IsActive);

public sealed record GetWorkStatusesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<WorkStatusSummary>>;

public sealed record CreateWorkStatusCommand(string NameAr) : ICommand<Guid>;

public sealed record UpdateWorkStatusCommand(Guid Id, string NameAr, bool IsActive) : ICommand;

public sealed record WorkStatusLookupItem(Guid Id, string NameAr, bool IsActive);

public sealed record HealthStatusSummary(Guid Id, string NameAr, bool IsActive);

public sealed record GetHealthStatusesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<HealthStatusSummary>>;

public sealed record CreateHealthStatusCommand(string NameAr) : ICommand<Guid>;

public sealed record UpdateHealthStatusCommand(Guid Id, string NameAr, bool IsActive) : ICommand;

public sealed record HealthStatusLookupItem(Guid Id, string NameAr, bool IsActive);

public sealed record IncomeStatusSummary(Guid Id, string NameAr, bool IsActive);

public sealed record GetIncomeStatusesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<IncomeStatusSummary>>;

public sealed record CreateIncomeStatusCommand(string NameAr) : ICommand<Guid>;

public sealed record UpdateIncomeStatusCommand(Guid Id, string NameAr, bool IsActive) : ICommand;

public sealed record IncomeStatusLookupItem(Guid Id, string NameAr, bool IsActive);
