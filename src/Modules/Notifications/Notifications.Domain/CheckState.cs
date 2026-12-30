namespace Notifications.Domain;

/// <summary>When the check last ran, and when it last deleted: one row, so a restart starts neither the minute nor the day again.</summary>
internal sealed class CheckState
{
    public const int OnlyId = 1;

    public int Id { get; private init; } = OnlyId;

    public DateTimeOffset LastRunAtUtc { get; private set; }

    /// <summary>The last Cairo day on which old notifications were deleted.</summary>
    public DateOnly? LastDeletionOn { get; private set; }

    public void Ran(DateTimeOffset atUtc) => LastRunAtUtc = atUtc;

    public void Deleted(DateOnly today) => LastDeletionOn = today;
}
