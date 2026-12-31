using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Notifications.Domain;

namespace Notifications.Infrastructure.Check;

/// <summary>Deletes what is past <see cref="Retention.KeptFor"/>, in the first check of a Cairo day. It is a step of its own with its own
/// stored day, and it touches nothing outside <c>ntf</c>.</summary>
internal sealed class DailyDeletion(NotificationsDbContext db, IKindRules kinds)
{
    public async Task RunAsync(CheckState state, DateTimeOffset now, CancellationToken ct)
    {
        DateOnly today = OrganizationCalendar.ToLocalDate(now);
        if (state.LastDeletionOn >= today)
        {
            return;
        }

        await db.Notifications.Where(Retention.IsOver(now, kinds.OnlyInform)).ExecuteDeleteAsync(ct);
        await db.Matters.Where(Retention.IsLongSolved(now))
            .Where(m => !db.Set<NotificationMatter>().Any(l => l.MatterId == m.Id))
            .ExecuteDeleteAsync(ct);
        await db.Pushes.Where(Retention.IsLongDone(now)).ExecuteDeleteAsync(ct);
        await db.Devices.Where(Retention.IsLongQuiet(now)).ExecuteDeleteAsync(ct);
        state.Deleted(today);
    }
}
