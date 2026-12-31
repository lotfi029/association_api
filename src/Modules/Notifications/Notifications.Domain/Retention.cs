using System.Linq.Expressions;

namespace Notifications.Domain;

/// <summary>How long a notification is kept, and the devices and pushes that carry it (association_docs#306). The owner's exception to BR-007, for
/// these only (association_docs#282): they are messages about records, and the records stay in their modules. The database runs these rules as they are written here.</summary>
internal static class Retention
{
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(90);

    /// <summary>Its last matter was solved <see cref="KeptFor"/> ago or earlier. One of a kind that only informs waits for nothing, so
    /// it counts from when it was sent. One that still waits is kept, with every record it was sent with.</summary>
    public static Expression<Func<Notification, bool>> IsOver(DateTimeOffset now, int[] onlyInform)
    {
        DateTimeOffset endedBy = now - KeptFor;
        return n => onlyInform.Contains(n.Kind)
            ? n.SentAtUtc <= endedBy
            : n.Matters.All(l => l.Matter.SolvedAtUtc != null && l.Matter.SolvedAtUtc <= endedBy);
    }

    /// <summary>It was sent, or given up, <see cref="KeptFor"/> ago or earlier.</summary>
    public static Expression<Func<Push, bool>> IsLongDone(DateTimeOffset now)
    {
        DateTimeOffset endedBy = now - KeptFor;
        return p => p.EndedAtUtc != null && p.EndedAtUtc <= endedBy;
    }

    /// <summary>A device ends when nobody signed in there for <see cref="DeviceEmployee.QuietAfter"/>, and goes <see cref="KeptFor"/> after that,
    /// with what anyone chose there. A push for it has ended long before.</summary>
    public static Expression<Func<Device, bool>> IsLongQuiet(DateTimeOffset now)
    {
        DateTimeOffset lastSignInBy = now - KeptFor - DeviceEmployee.QuietAfter;
        return d => d.Employees.All(e => e.LastSignInAtUtc <= lastSignInBy);
    }

    /// <summary>A matter goes once no notification holds it. One that still waits, or ended lately, is kept all the same: without it the
    /// record would be news again.</summary>
    public static Expression<Func<Matter, bool>> IsLongSolved(DateTimeOffset now)
    {
        DateTimeOffset endedBy = now - KeptFor;
        return m => m.SolvedAtUtc != null && m.SolvedAtUtc <= endedBy;
    }
}
