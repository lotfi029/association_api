using BuildingBlocks;
using Microsoft.Extensions.Options;

namespace Notifications.Infrastructure.Pushing;

/// <summary>When a device may show a push: from the morning to the evening, in Cairo. The night is from an evening to the next morning.</summary>
internal sealed class PushHours(IOptions<NotificationOptions> options)
{
    public bool IsNight(DateTimeOffset now)
    {
        int hour = OrganizationCalendar.ToLocalTime(now).Hour;
        return hour < options.Value.MorningHour || hour >= options.Value.EveningHour;
    }

    /// <summary>It is day, and the last check was before this day's morning: also later that day, when the server was down at the hour.</summary>
    public bool IsMorning(DateTimeOffset now, DateTimeOffset lastCheckAt) =>
        !IsNight(now) && lastCheckAt < At(OrganizationCalendar.ToLocalDate(now), options.Value.MorningHour);

    /// <summary>When this day's pushes end.</summary>
    public DateTimeOffset EveningOf(DateTimeOffset now) => At(OrganizationCalendar.ToLocalDate(now), options.Value.EveningHour);

    /// <summary>A trial goes at any hour, for its person has just asked for it. An hour later it would only puzzle them, and one of the day ends with it.</summary>
    public DateTimeOffset TrialUntil(DateTimeOffset now)
    {
        DateTimeOffset inAnHour = now.AddHours(1);
        return IsNight(now) || inAnHour < EveningOf(now) ? inAnHour : EveningOf(now);
    }

    /// <summary>When the night before this morning began.</summary>
    public DateTimeOffset EveningBefore(DateTimeOffset morning) => At(OrganizationCalendar.ToLocalDate(morning).AddDays(-1), options.Value.EveningHour);

    private static DateTimeOffset At(DateOnly day, int hour) => new(OrganizationCalendar.LocalHourUtc(day, hour));
}
