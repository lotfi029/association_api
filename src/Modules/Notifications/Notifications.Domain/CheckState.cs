namespace Notifications.Domain;

/// <summary>When the check last ran, when it last deleted, and what it has still to catch up since the center was opened for everyone: one
/// row, so a restart starts none of them again.</summary>
internal sealed class CheckState
{
    public const int OnlyId = 1;

    private CheckState()
    {
    }

    /// <summary>The first check ever. A center that starts open has nobody to catch up.</summary>
    public CheckState(bool openForAll) => OpenForAll = openForAll;

    public int Id { get; private init; } = OnlyId;

    public DateTimeOffset LastRunAtUtc { get; private set; }

    /// <summary>The last Cairo day on which old notifications were deleted.</summary>
    public DateOnly? LastDeletionOn { get; private set; }

    /// <summary>Whether the last check told everyone, or «مدير النظام» alone.</summary>
    public bool OpenForAll { get; private set; }

    /// <summary>The day of the last morning before the center was opened for everyone; the one after it catches up.</summary>
    public DateOnly? CatchUpAfter { get; private set; }

    /// <summary>The kinds whose open matters are still to be told to those who were not told of them while the center was closed.</summary>
    public int[] CatchUpKinds { get; private set; } = [];

    public void Ran(DateTimeOffset atUtc) => LastRunAtUtc = atUtc;

    public void Deleted(DateOnly today) => LastDeletionOn = today;

    /// <summary>What the setting says at this check. When it was closed until now, the next morning (<paramref name="hour"/>, on the
    /// organisation's own clock) catches up <paramref name="kinds"/>.</summary>
    public void Open(bool forAll, IEnumerable<int> kinds, DateTime localNow, int hour)
    {
        if (!forAll)
        {
            (CatchUpAfter, CatchUpKinds) = (null, []);
        }
        else if (!OpenForAll)
        {
            var today = DateOnly.FromDateTime(localNow);
            (CatchUpAfter, CatchUpKinds) = (localNow.Hour >= hour ? today : today.AddDays(-1), [.. kinds]);
        }

        OpenForAll = forAll;
    }

    /// <summary>The kinds to catch up now.</summary>
    public int[] CatchUpDue(DateTime localNow, int hour) => Morning.IsDue(CatchUpAfter, localNow, hour) ? CatchUpKinds : [];

    /// <summary>These were answered and told; the others are asked again at the next check.</summary>
    public void CaughtUp(IEnumerable<int> kinds) => CatchUpKinds = [.. CatchUpKinds.Except(kinds)];
}
