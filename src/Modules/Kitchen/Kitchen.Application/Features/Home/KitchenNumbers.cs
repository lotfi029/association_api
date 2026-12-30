using Kitchen.Domain.Settings;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Home;

/// <summary>The kitchen's hours and days (association_docs#292), in the production settings: a page and its notification read the same
/// ones. The defaults while nothing was saved.</summary>
internal sealed record KitchenNumbers(int LineShortDays, int LineFinishDays)
{
    public static async Task<KitchenNumbers> ReadAsync(KitchenDbContext db, CancellationToken ct)
    {
        var set = await db.ProductionSettings.AsNoTracking().Where(s => s.Id == ProductionSetting.SingletonId)
            .Select(s => new { s.LineShortDays, s.LineFinishDays }).FirstOrDefaultAsync(ct);
        return set is null
            ? new(ProductionSetting.DefaultLineShortDays, ProductionSetting.DefaultLineFinishDays)
            : new(set.LineShortDays, set.LineFinishDays);
    }
}
