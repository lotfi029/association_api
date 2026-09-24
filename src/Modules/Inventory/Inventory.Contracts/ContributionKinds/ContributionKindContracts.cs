using BuildingBlocks.Messaging;

namespace Inventory.Contracts.ContributionKinds;

public sealed record ContributionKindSummary(Guid Id, string NameAr, string? NameEn, bool RoutesToInventory, bool IsActive);

public sealed record GetContributionKindsQuery(bool IncludeInactive) : IQuery<IReadOnlyList<ContributionKindSummary>>;

public sealed record CreateContributionKindCommand(string NameAr, string? NameEn, bool RoutesToInventory) : ICommand<Guid>;

public sealed record UpdateContributionKindCommand(Guid Id, string NameAr, string? NameEn, bool IsActive) : ICommand;
