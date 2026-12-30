namespace Notifications.Domain;

/// <summary>When the check last ran: one row, so a restart does not start the minute again.</summary>
internal sealed class CheckState
{
    public const int OnlyId = 1;

    public int Id { get; private init; } = OnlyId;

    public DateTimeOffset LastRunAtUtc { get; private set; }

    public void Ran(DateTimeOffset atUtc) => LastRunAtUtc = atUtc;
}
