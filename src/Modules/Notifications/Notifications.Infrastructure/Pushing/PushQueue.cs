using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Notifications.Domain;
using Notifications.Infrastructure.Check;

namespace Notifications.Infrastructure.Pushing;

/// <summary>Which pushes the new notifications make: one for each device that its owner turned on, unless nothing waits in
/// them.</summary>
internal sealed class PushQueue(NotificationsDbContext db, IKindRules kinds, IOptions<PushOptions> options)
{
    /// <summary>Adds them for the caller to save, in one transaction with the notifications. False when there are none.</summary>
    public async Task<bool> AddAsync(IReadOnlyCollection<Notification> sent, DateTimeOffset now, CancellationToken ct)
    {
        // A push always means work: a kind that only informs is in the bell alone.
        Notification[] pushed = options.Value.IsOn ? [.. sent.Where(n => !kinds.OnlyInform.Contains(n.Kind))] : [];
        if (pushed.Length == 0)
        {
            return false;
        }

        Guid[] people = [.. pushed.Select(n => n.EmployeeId).Distinct()];
        ILookup<Guid, Guid> devices = (await db.Set<DeviceEmployee>()
                .Where(e => people.Contains(e.EmployeeId) && e.IsOwner && e.IsOn && !e.IsPaused)
                .Select(e => new { e.EmployeeId, e.DeviceId })
                .ToListAsync(ct))
            .ToLookup(e => e.EmployeeId, e => e.DeviceId);
        Push[] pushes = [.. pushed.SelectMany(n => devices[n.EmployeeId], (n, deviceId) => Push.Of(n, deviceId, now))];
        db.Pushes.AddRange(pushes);
        return pushes.Length > 0;
    }
}
