using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Seasons;

/// <summary>RD2 (P5): the suppliers that sponsor a meal, a production order or a season - ids only, org-wide.</summary>
internal sealed class KitchenSponsorReader(KitchenDbContext db) : IKitchenSponsorReader
{
#pragma warning disable AMS0002 // RD2 (P5): the sponsors list's kitchen facet - org-wide supplier ids only (no kitchen data leaves).
    public async Task<IReadOnlyList<Guid>> SponsoredSupplierIdsAsync(CancellationToken ct = default) =>
        await db.Meals.AsNoTracking().Where(m => m.SponsorSupplierId != null).Select(m => m.SponsorSupplierId!.Value)
            .Union(db.ProductionOrders.AsNoTracking().Where(o => o.SponsorSupplierId != null).Select(o => o.SponsorSupplierId!.Value))
            .Union(db.SeasonSponsors.AsNoTracking().Where(s => s.IsActive).Select(s => s.SupplierId))
            .ToListAsync(ct);
#pragma warning restore AMS0002
}
