namespace Notifications.Domain;

/// <summary>What one person was told, once: one kind, with the matters it was sent with. Its text is not kept; it is made when it is
/// read.</summary>
internal sealed class Notification
{
    private readonly List<NotificationMatter> _matters = [];

    private Notification()
    {
    }

    public Notification(Guid employeeId, int kind, IEnumerable<Matter> matters, DateTimeOffset sentAtUtc, Stage stage = Stage.None, int? days = null)
    {
        Id = Guid.CreateVersion7();
        EmployeeId = employeeId;
        Kind = kind;
        SentAtUtc = sentAtUtc;
        Stage = stage;
        Days = days;
        _matters.AddRange(matters.Select(m => new NotificationMatter(Id, m)));
    }

    public Guid Id { get; private init; }
    public Guid EmployeeId { get; private init; }
    public int Kind { get; private init; }
    public Stage Stage { get; private init; }

    /// <summary>The number of days its text says, as the setting was when it was sent; null when the text says none.</summary>
    public int? Days { get; private init; }

    /// <summary>Which of its kind's texts it says, for a kind that says one of several things; else 0.</summary>
    public int Text { get; init; }

    public DateTimeOffset SentAtUtc { get; private init; }

    /// <summary>When this person opened it, or marked it read. It says nothing about the matter.</summary>
    public DateTimeOffset? ReadAtUtc { get; private set; }

    public IReadOnlyCollection<NotificationMatter> Matters => _matters;

    public void Read(DateTimeOffset atUtc) => ReadAtUtc ??= atUtc;
}

/// <summary>That a notification holds a matter.</summary>
internal sealed class NotificationMatter
{
    private NotificationMatter()
    {
    }

    public NotificationMatter(Guid notificationId, Matter matter)
    {
        NotificationId = notificationId;
        MatterId = matter.Id;
        Matter = matter;
    }

    public Guid NotificationId { get; private init; }
    public Guid MatterId { get; private init; }
    public Matter Matter { get; private init; } = null!;
}
