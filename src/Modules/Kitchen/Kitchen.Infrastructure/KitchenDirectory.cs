using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure;

internal sealed class KitchenDirectory(KitchenDbContext db) : IKitchenDirectory
{
    public async Task<IReadOnlyList<KitchenRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        await db.Kitchens.AsNoTracking()
            .Where(k => ids.Contains(k.Id))
            .Select(k => new KitchenRef(k.Id, k.NameAr, k.NameEn, k.IsActive))
            .ToListAsync(ct);
}
