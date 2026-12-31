using BuildingBlocks;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Notifications.Application.Kinds;
using Notifications.Domain;
using Notifications.Infrastructure;
using Notifications.Infrastructure.Receivers;

namespace Notifications.Application.Features;

/// <summary>What the caller may read now. A notification is shown by the matters in it that the reader may act on this moment, so one who
/// lost the permission, the fund or the department no longer sees it, and it is back when that is.</summary>
internal sealed class MyNotifications(
    NotificationsDbContext db, ICurrentUser currentUser, IEmployeeAccessReader access, PeopleReach reach, IOptions<NotificationOptions> options)
{
    public async Task<ReadableNotifications> GetAsync(CancellationToken ct)
    {
        var me = Guid.Parse(currentUser.UserId!);
        EmployeeAccess? person = await access.GetAsync(me, ct);
        if (person is null || !options.Value.IsOpenFor(person))
        {
            return new ReadableNotifications(db, null);
        }

        return new ReadableNotifications(db, new Receiver(me, person.Permissions)
        {
            Funds = (await reach.FundsAsync([person], ct)).GetValueOrDefault(me, Reached.Nothing),
            Departments = (await reach.DepartmentsAsync([person], ct)).GetValueOrDefault(me, Reached.Nothing),
        });
    }
}

/// <param name="db">The module's own.</param>
/// <param name="reader">Null for someone who has no notifications at all.</param>
internal sealed class ReadableNotifications(NotificationsDbContext db, Receiver? reader)
{
    // A kind this version does not know (an older version runs again after a newer one) has no text to show.
    private static readonly int[] KnownKinds = [.. KindCatalogue.All.Select(k => k.Kind)];

    /// <summary>Nothing waits in these, so they are never «تم»: the end of a matter changes nothing for the reader.</summary>
    private static readonly int[] OnlyInform = [.. KindCatalogue.All.Where(k => k.OnlyInforms).Select(k => k.Kind)];

    private readonly Guid? _me = reader?.EmployeeId;

    private readonly IQueryable<Matter> _matters = db.Matters.Where(reader?.MayActOn() ?? (m => false));

    /// <summary>The links to the matters the reader may act on.</summary>
    public IQueryable<NotificationMatter> Links => db.Set<NotificationMatter>().Where(l => _matters.Select(m => m.Id).Contains(l.MatterId));

    public IQueryable<Notification> All => Mine.Where(n => Links.Any(l => l.NotificationId == n.Id));

    /// <summary>All of them, or only what is unread, or what waits, or both.</summary>
    public async Task<IQueryable<Notification>> AskedAsync(bool unread, bool waiting, CancellationToken ct)
    {
        if (!unread && !waiting)
        {
            return All;
        }

        // What waits is read of what the reader may act on already, so it does not start from All.
        IQueryable<Notification> asked = unread ? Mine.Where(n => n.ReadAtUtc == null) : Mine;
        IQueryable<Notification> thatWait = await ThatWaitAsync(asked, ct);
        // Not opened, and not «تم»: what is finished is never unread. One that only informs is unread until it is opened, and never waits.
        return waiting
            ? thatWait
            : thatWait.Concat(asked.Where(n => OnlyInform.Contains(n.Kind) && Links.Any(l => l.NotificationId == n.Id)));
    }

    private IQueryable<Notification> Mine => db.Notifications.Where(n => n.EmployeeId == _me && KnownKinds.Contains(n.Kind));

    /// <summary>Something in it still waits for an action: not «تم», and not one that only informs.</summary>
    private async Task<IQueryable<Notification>> ThatWaitAsync(IQueryable<Notification> notifications, CancellationToken ct)
    {
        // The matters that still wait are few beside 90 days of notifications, so they are read first and looked for by their ids: the number,
        // which every open page asks for each minute, takes less than half the database's time (association_docs#304).
        Guid[] waiting = await _matters.Where(m => m.SolvedAtUtc == null).Select(m => m.Id).ToArrayAsync(ct);
        return notifications.Where(n => !OnlyInform.Contains(n.Kind)
            && db.Set<NotificationMatter>().Any(l => l.NotificationId == n.Id && waiting.Contains(l.MatterId)));
    }
}
