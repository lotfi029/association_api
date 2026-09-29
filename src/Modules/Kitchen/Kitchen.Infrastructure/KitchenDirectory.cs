using BuildingBlocks.Persistence;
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

    public async Task<IReadOnlyList<KitchenRef>> SearchAsync(string? search, int take, bool activeOnly, CancellationToken ct = default)
    {
        string? pattern = LikePattern.Contains(search);
        return await db.Kitchens.AsNoTracking()
            .Where(k => !activeOnly || k.IsActive)
            .Where(k => pattern == null || EF.Functions.ILike(k.NameAr, pattern, LikePattern.EscapeChar)
                || k.NameEn != null && EF.Functions.ILike(k.NameEn, pattern, LikePattern.EscapeChar))
            .OrderBy(k => k.NameAr).ThenBy(k => k.Id)
            .Take(take)
            .Select(k => new KitchenRef(k.Id, k.NameAr, k.NameEn, k.IsActive))
            .ToListAsync(ct);
    }
}
