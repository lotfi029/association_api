namespace Notifications.Domain;

/// <summary>One push for one device: saved first, and sent by a loop of its own (association_docs#306). Its text is not kept; it is made when
/// it is sent.</summary>
internal sealed class Push
{
    private Push()
    {
    }

    public static Push Of(Notification notification, Guid deviceId, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        DeviceId = deviceId,
        EmployeeId = notification.EmployeeId,
        What = PushWhat.Notification,
        NotificationId = notification.Id,
        SavedAtUtc = now,
        NextTryAtUtc = now,
    };

    /// <summary>That it works: sent when a person turns a device on.</summary>
    public static Push Trial(Guid deviceId, Guid employeeId, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        DeviceId = deviceId,
        EmployeeId = employeeId,
        What = PushWhat.Trial,
        SavedAtUtc = now,
        NextTryAtUtc = now,
    };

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

    /// <summary>It is worth nothing after this. Null: no end is set yet (association_docs#311).</summary>
    public DateTimeOffset? UntilUtc { get; private init; }

    public DateTimeOffset? EndedAtUtc { get; private init; }
    public PushEnd? End { get; private init; }
}

/// <summary>What a push shows.</summary>
internal enum PushWhat
{
    Notification = 1,
    Trial = 2,
}

/// <summary>How a push ended.</summary>
internal enum PushEnd
{
    /// <summary>The push server took it. Whether the device showed it, nobody tells us.</summary>
    Sent = 1,

    /// <summary>The push server refused it, or gave no answer.</summary>
    Failed = 2,
}
