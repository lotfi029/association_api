using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Notifications.Domain;
using Notifications.Infrastructure.Check;

namespace Notifications.Infrastructure.Pushing;

/// <summary>Which pushes a check makes, one for each device that its owner turned on: by day one for each new notification, unless nothing
/// waits in it; in the first check of the morning one for each person, for all that is new since the evening; at night none.</summary>
internal sealed class PushQueue(NotificationsDbContext db, IKindRules kinds, PushHours hours, MorningNews morningNews, IOptions<PushOptions> options)
{
    /// <summary>Adds them for the caller to save, in one transaction with the notifications. False when there are none.</summary>
    /// <param name="sent">The new notifications, not saved yet.</param>
    /// <param name="now">When this check began.</param>
    /// <param name="lastCheckAt">When the one before it began.</param>
    /// <param name="ct">Stops it.</param>
    public async Task<bool> AddAsync(IReadOnlyCollection<Notification> sent, DateTimeOffset now, DateTimeOffset lastCheckAt, CancellationToken ct)
    {
        if (!options.Value.IsOn || hours.IsNight(now))
        {
            return false;
        }

        // A push always means work: a kind that only informs is in the bell alone.
        Notification[] pushed = [.. sent.Where(n => !kinds.OnlyInform.Contains(n.Kind))];
        bool isMorning = hours.IsMorning(now, lastCheckAt);
        Guid[] people =
        [
            .. pushed.Select(n => n.EmployeeId)
                .Union(isMorning ? await morningNews.Of(now).Select(n => n.EmployeeId).Distinct().ToListAsync(ct) : []),
        ];
        if (people.Length == 0)
        {
            return false;
        }

        ILookup<Guid, Guid> devices = (await db.Set<DeviceEmployee>()
                .Where(DeviceEmployee.GetsPushes(now))
                .Where(e => people.Contains(e.EmployeeId) && db.Devices.Any(d => d.Id == e.DeviceId && d.Endpoint != null))
                .Select(e => new { e.EmployeeId, e.DeviceId })
                .ToListAsync(ct))
            .ToLookup(e => e.EmployeeId, e => e.DeviceId);
        DateTimeOffset evening = hours.EveningOf(now);
        Push[] pushes = isMorning
            ? [.. people.SelectMany(id => devices[id], (id, deviceId) => Push.Morning(deviceId, id, now, evening))]
            : [.. pushed.SelectMany(n => devices[n.EmployeeId], (n, deviceId) => Push.Of(n, deviceId, now, evening))];
        db.Pushes.AddRange(pushes);
        return pushes.Length > 0;
    }
}
