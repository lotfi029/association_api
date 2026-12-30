using BuildingBlocks;
using Kitchen.Contracts;
using Kitchen.Domain.Enums;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Kitchen.Application.Features.Waiting;

/// <summary>Kind 27: the meal documents whose planned day has come and that were not handed out. One left behind still waits, and is not
/// told again.</summary>
internal sealed class MealsToHandOutWaiting(KitchenDbContext db, TimeProvider time) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [KitchenKinds.MealsToHandOut];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(time);
        var documents = await db.MealDistributions.AsNoTracking()
            .Where(d => (d.Status == MealDistributionStatus.Draft || d.Status == MealDistributionStatus.Approved) && d.PlannedDate <= today)
            .Select(d => new { d.Id, d.Number, d.PlannedDate }).ToListAsync(ct);
        return
        [
            .. documents.Select(d => new WaitingRecord(
                KitchenKinds.MealsToHandOut, d.Id, d.Number, [KitchenPermissions.MealDistributions.Confirm], d.PlannedDate)),
        ];
    }
}
