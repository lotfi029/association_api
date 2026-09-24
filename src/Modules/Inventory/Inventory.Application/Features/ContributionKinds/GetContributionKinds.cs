using BuildingBlocks.Messaging;
using Inventory.Contracts.ContributionKinds;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.ContributionKinds;

internal sealed class GetContributionKindsHandler(InventoryDbContext db)
    : IQueryHandler<GetContributionKindsQuery, IReadOnlyList<ContributionKindSummary>>
{
    public async Task<Result<IReadOnlyList<ContributionKindSummary>>> HandleAsync(GetContributionKindsQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Lookups.ContributionKind> kinds = db.ContributionKinds;
        if (!query.IncludeInactive)
        {
            kinds = kinds.Where(k => k.IsActive);
        }

        List<ContributionKindSummary> summaries = await kinds
            .OrderBy(k => k.NameAr).ThenBy(k => k.Id)
            .Select(k => new ContributionKindSummary(k.Id, k.NameAr, k.NameEn, k.RoutesToInventory, k.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<ContributionKindSummary>>(summaries);
    }
}
