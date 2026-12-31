namespace Notifications.Domain;

/// <summary>The last day a morning kind was told on. One row for each kind, so a kind whose module did not answer is asked again the same
/// day, and one that is new to the system has its first morning the day it arrives.</summary>
internal sealed class Morning
{
    private Morning()
    {
    }

    public Morning(int kind, DateOnly toldOn)
    {
        Kind = kind;
        ToldOn = toldOn;
    }

    public int Kind { get; private init; }
    public DateOnly ToldOn { get; private set; }

    public void Told(DateOnly on) => ToldOn = on;

    /// <summary>From <paramref name="hour"/> on, once a day: also later that day, when the server was down at the hour.</summary>
    /// <param name="toldOn">Null for a kind that was never told.</param>
    /// <param name="localNow">The organisation's own clock (Cairo).</param>
    /// <param name="hour">The hour of the morning, 0 to 23.</param>
    public static bool IsDue(DateOnly? toldOn, DateTime localNow, int hour) =>
        localNow.Hour >= hour && (toldOn is null || toldOn < DateOnly.FromDateTime(localNow));
}
