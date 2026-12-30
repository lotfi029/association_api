using BuildingBlocks;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Notifications.Application.Kinds;
using Notifications.Domain;
using Notifications.Infrastructure;

namespace Notifications.Application.Features;

/// <summary>What the caller may read now. A notification is shown by the matters in it that the reader may act on this moment, so one who
/// lost the permission no longer sees it, and it is back when the permission is.</summary>
internal sealed class MyNotifications(
    NotificationsDbContext db, ICurrentUser currentUser, IEmployeeAccessReader access, IOptions<NotificationOptions> options)
{
    public async Task<ReadableNotifications> GetAsync(CancellationToken ct)
    {
        var me = Guid.Parse(currentUser.UserId!);
        EmployeeAccess? person = await access.GetAsync(me, ct);
        string[] held = person is not null && options.Value.IsOpenFor(person) ? [.. person.Permissions] : [];
        return new ReadableNotifications(db, me, held);
    }
}

internal sealed class ReadableNotifications(NotificationsDbContext db, Guid me, string[] held)
{
    // A kind this version does not know (an older version runs again after a newer one) has no text to show.
    private static readonly int[] KnownKinds = [.. KindCatalogue.All.Select(k => k.Kind)];

    /// <summary>The links to the matters the reader may act on.</summary>
    public IQueryable<NotificationMatter> Links => db.Set<NotificationMatter>().Where(l => l.Matter.AnyOf.Any(p => held.Contains(p)));

    public IQueryable<Notification> All => db.Notifications
        .Where(n => n.EmployeeId == me && KnownKinds.Contains(n.Kind) && Links.Any(l => l.NotificationId == n.Id));

    /// <summary>Something in it still waits: not «تم».</summary>
    public IQueryable<Notification> Waiting(IQueryable<Notification> notifications) =>
        notifications.Where(n => Links.Any(l => l.NotificationId == n.Id && l.Matter.SolvedAtUtc == null));

    /// <summary>Not opened, and not «تم»: what is finished is never unread.</summary>
    public IQueryable<Notification> Unread(IQueryable<Notification> notifications) => Waiting(notifications.Where(n => n.ReadAtUtc == null));
}
