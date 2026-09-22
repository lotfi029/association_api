using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Lookups;

public sealed record SocialStatusSummary(Guid Id, string NameAr, string? NameEn, bool IsActive);

public sealed record GetSocialStatusesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<SocialStatusSummary>>;

public sealed record CreateSocialStatusCommand(string NameAr, string? NameEn) : ICommand<Guid>;

public sealed record UpdateSocialStatusCommand(Guid Id, string NameAr, string? NameEn, bool IsActive) : ICommand;

public sealed record CaseTypeSummary(Guid Id, string NameAr, string? NameEn, bool IsActive);

public sealed record GetCaseTypesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<CaseTypeSummary>>;

public sealed record CreateCaseTypeCommand(string NameAr, string? NameEn) : ICommand<Guid>;

public sealed record UpdateCaseTypeCommand(Guid Id, string NameAr, string? NameEn, bool IsActive) : ICommand;
