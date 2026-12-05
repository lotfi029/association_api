using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure;

/// <summary>RD2 (P5) / PNK: the suppliers that sponsor a production line - ids only, org-wide.</summary>
internal sealed class KitchenSponsorReader(KitchenDbContext db) : IKitchenSponsorReader
{
    public async Task<IReadOnlyList<Guid>> SponsoredSupplierIdsAsync(CancellationToken ct = default) =>
        await db.ProductionLines.AsNoTracking().Where(l => l.SponsorSupplierId != null).Select(l => l.SponsorSupplierId!.Value)
            .Distinct().ToListAsync(ct);
}
