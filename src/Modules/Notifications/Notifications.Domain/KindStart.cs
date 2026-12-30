namespace Notifications.Domain;

/// <summary>That a kind which tells of what happened was live from then on: it was answered for the first time, and what that answer held
/// was told to nobody. One row for each such kind.</summary>
internal sealed class KindStart
{
    private KindStart()
    {
    }

    public KindStart(int kind, DateTimeOffset atUtc)
    {
        Kind = kind;
        AtUtc = atUtc;
    }

    public int Kind { get; private init; }
    public DateTimeOffset AtUtc { get; private init; }
}
