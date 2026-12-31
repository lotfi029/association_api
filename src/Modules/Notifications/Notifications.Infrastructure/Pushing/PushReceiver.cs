using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Notifications.Domain;
using Notifications.Infrastructure.Receivers;

namespace Notifications.Infrastructure.Pushing;

/// <summary>Whether a push may still go to its person on its device, asked just before it is sent (association_docs#309): the device is theirs and
/// on, they signed in there lately and after their last password change, and they may sign in now.</summary>
internal sealed class PushReceiver(NotificationsDbContext db, IEmployeeAccessReader access, PeopleReach reach, IOptions<NotificationOptions> options)
{
    /// <summary>The person with what they hold and reach now; null when nothing may be sent to them there.</summary>
    public async Task<Receiver?> OfAsync(Push push, DateTimeOffset now, CancellationToken ct)
    {
        DateTimeOffset? signedInAt = await db.Set<DeviceEmployee>()
            .Where(DeviceEmployee.GetsPushes(now))
            .Where(e => e.DeviceId == push.DeviceId && e.EmployeeId == push.EmployeeId)
            .Select(e => (DateTimeOffset?)e.LastSignInAtUtc)
            .SingleOrDefaultAsync(ct);
        return signedInAt is not null
            && await access.GetAsync(push.EmployeeId, ct) is { IsLockedOut: false } person
            && options.Value.IsOpenFor(person)
            && !(person.PasswordChangedAtUtc >= signedInAt)
                ? await reach.ReceiverAsync(person, ct)
                : null;
    }
}
