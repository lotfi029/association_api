namespace Notifications.Domain;

/// <summary>One push for one device: saved first, and sent by a loop of its own (association_docs#306). Its text is not kept; it is made when
/// it is sent.</summary>
internal sealed class Push
{
    private Push()
    {
    }

    public static Push Of(Notification notification, Guid deviceId, DateTimeOffset now, DateTimeOffset until) => new()
    {
        Id = Guid.CreateVersion7(),
        DeviceId = deviceId,
        EmployeeId = notification.EmployeeId,
        What = PushWhat.Notification,
        NotificationId = notification.Id,
        SavedAtUtc = now,
        NextTryAtUtc = now,
        UntilUtc = until,
    };

    /// <summary>The one push of a person's morning. What it says is looked up when it is sent.</summary>
    public static Push Morning(Guid deviceId, Guid employeeId, DateTimeOffset now, DateTimeOffset until) => new()
    {
        Id = Guid.CreateVersion7(),
        DeviceId = deviceId,
        EmployeeId = employeeId,
        What = PushWhat.Morning,
        SavedAtUtc = now,
        NextTryAtUtc = now,
        UntilUtc = until,
    };

    /// <summary>That it works: sent when a person turns a device on.</summary>
    public static Push Trial(Guid deviceId, Guid employeeId, DateTimeOffset now, DateTimeOffset until) => new()
    {
        Id = Guid.CreateVersion7(),
        DeviceId = deviceId,
        EmployeeId = employeeId,
        What = PushWhat.Trial,
        SavedAtUtc = now,
        NextTryAtUtc = now,
        UntilUtc = until,
    };

    /// <summary>How long after each try the next one comes. After the last there is none.</summary>
    private static readonly TimeSpan[] Waits = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60)];

    /// <summary>When to try again one that the push server could not take now; null: it is given up.</summary>
    /// <param name="tries">How often it was tried.</param>
    /// <param name="now">When the last try ended.</param>
    /// <param name="asked">When the push server wants it; one that is over says nothing.</param>
    /// <param name="until">From then on it is not sent any more.</param>
    public static DateTimeOffset? TryAgainAt(int tries, DateTimeOffset now, DateTimeOffset? asked, DateTimeOffset until)
    {
        if (tries > Waits.Length)
        {
            return null;
        }

        DateTimeOffset next = asked > now ? asked.Value : now + Waits[tries - 1];
        return next < until ? next : null;
    }

    public Guid Id { get; private init; }
    public Guid DeviceId { get; private init; }
    public Device Device { get; private init; } = null!;
    public Guid EmployeeId { get; private init; }
    public PushWhat What { get; private init; }

    /// <summary>The one it shows; null for one that shows none.</summary>
    public Guid? NotificationId { get; private init; }

    public Notification? Notification { get; private init; }
    public DateTimeOffset SavedAtUtc { get; private init; }

    /// <summary>When to send it. While it is being sent this is a little later, so that one whose server stopped in the middle is sent
    /// again. Null once it has ended.</summary>
    public DateTimeOffset? NextTryAtUtc { get; private init; }

    /// <summary>How often it was tried.</summary>
    public int Tries { get; private init; }

    /// <summary>From then on it is not sent any more, and the push server drops it if the device could not be reached: the evening of the day it was
    /// saved, and an hour at most for the trial.</summary>
    public DateTimeOffset UntilUtc { get; private init; }

    public DateTimeOffset? EndedAtUtc { get; private init; }
    public PushEnd? End { get; private init; }
}

/// <summary>What a push shows.</summary>
internal enum PushWhat
{
    Notification = 1,
    Trial = 2,

    /// <summary>What is new since the evening before: one notification itself, or how many there are.</summary>
    Morning = 3,
}

/// <summary>How a push ended.</summary>
internal enum PushEnd
{
    /// <summary>The push server took it. Whether the device showed it, nobody tells us.</summary>
    Sent = 1,

    /// <summary>The push server refused it, or could not take it as often as it was tried.</summary>
    Failed = 2,

    /// <summary>It was not sent: when its turn came it was evening, it was for nobody there any more, or there was nothing to say.</summary>
    Dropped = 3,

    /// <summary>The push server does not know the device's address any more, so it is removed.</summary>
    DeviceGone = 4,
}
