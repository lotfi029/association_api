using BuildingBlocks.Messaging;
using Kitchen.Contracts.Kitchens;
using Kitchen.Domain.Kitchens;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Kitchens;

/// <summary>Kitchen.Kitchens.View. Unscoped by design - the kitchen catalogue itself is
/// administrative master data, matching Inventory's own GetWarehousesHandler precedent
/// (K0 disagreement 6) - a Storekeeper needs to see every kitchen's name to pick one when
/// issuing, which only makes sense if the catalogue is readable to them.</summary>
internal sealed class GetKitchensHandler(KitchenDbContext db) : IQueryHandler<GetKitchensQuery, IReadOnlyList<KitchenSummary>>
{
    public async Task<Result<IReadOnlyList<KitchenSummary>>> HandleAsync(GetKitchensQuery query, CancellationToken ct = default)
    {
        IQueryable<KitchenSite> kitchens = db.Kitchens;
        if (!query.IncludeInactive)
        {
            kitchens = kitchens.Where(k => k.IsActive);
        }

        List<KitchenSummary> summaries = await kitchens
            .OrderBy(k => k.NameAr).ThenBy(k => k.Id)
            .Select(k => new KitchenSummary(k.Id, k.NameAr, k.NameEn, k.Location, k.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<KitchenSummary>>(summaries);
    }
}
