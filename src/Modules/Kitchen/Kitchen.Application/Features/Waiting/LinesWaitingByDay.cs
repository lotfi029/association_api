using BuildingBlocks;
using Kitchen.Application.Features.Home;
using Kitchen.Contracts;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Kitchen.Application.Features.Waiting;

/// <summary>Kinds 21 and 23: the lines of «المطلوب الآن» in the kitchen that follow a number of days, by the page's own rule
/// (<see cref="LinesWaiting"/>) and the kitchen's settings. Told in the morning.</summary>
internal sealed class LinesWaitingByDay(KitchenDbContext db, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [KitchenKinds.LineShortOfMaterials, KitchenKinds.LineToFinish];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        KitchenNumbers numbers = await KitchenNumbers.ReadAsync(db, ct);
        return
        [
            .. await WaitingLine.RecordsAsync(
                db, LinesWaiting.ShortOfMaterials(db, OrganizationCalendar.Today(timeProvider), numbers.LineShortDays),
                KitchenKinds.LineShortOfMaterials, KitchenPermissions.MaterialRequests.Submit, ct),
            .. await WaitingLine.RecordsAsync(
                db, LinesWaiting.InProductionSince(db, LinesWaiting.ToFinishSince(timeProvider.GetUtcNow().UtcDateTime, numbers.LineFinishDays)),
                KitchenKinds.LineToFinish, KitchenPermissions.Production.Produce, ct),
        ];
    }
}

internal static class WaitingLine
{
    /// <summary>A record for each line, called as the kitchen's page calls it: by its own name, else by its meal.</summary>
    public static async Task<List<WaitingRecord>> RecordsAsync(
        KitchenDbContext db, IQueryable<ProductionLine> lines, int kind, string permission, CancellationToken ct) =>
    [
        .. (await lines.Join(db.Meals, l => l.MealId, m => m.Id, (l, m) => new { l.Id, Name = l.NameAr ?? m.NameAr }).ToListAsync(ct))
            .Select(l => new WaitingRecord(kind, l.Id, l.Name, [permission])),
    ];
}
