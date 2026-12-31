namespace BuildingBlocks;

/// <summary>
/// INV-FIX-4/B7. Promoted from <c>Hr.Application.Features.Leaves.LeaveCalendar</c> (FIX-8) - the
/// same "what is today, locally" problem exists for every Inventory report/handler that compares a
/// plain local <see cref="DateOnly"/> (a distribution date, a transfer date, a report's "as of"
/// bound) against the clock: Egypt is always ahead of UTC (UTC+2 winter / UTC+3 summer), so a
/// UTC-derived "today" reports yesterday for 2-3 hours every night after Cairo has already rolled
/// over. HR's own <c>LeaveCalendar</c> now delegates to this type rather than duplicating the
/// logic, so HR's behavior is unchanged - only the implementation moved.
/// </summary>
public static class OrganizationCalendar
{
    private static readonly TimeZoneInfo EgyptTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    /// <summary>Today's date in Egypt local time, derived from <paramref name="timeProvider"/> -
    /// the single call site every "as of today" computation across HR and Inventory should route
    /// through.</summary>
    public static DateOnly Today(TimeProvider timeProvider) => ToLocalDate(timeProvider.GetUtcNow());

    /// <summary>Converts an already-obtained UTC instant to its Egypt local calendar date - for a
    /// caller that also needs the same <see cref="DateTimeOffset"/> for something else (e.g.
    /// passing <c>now</c> to a domain method), so it is not fetched twice.</summary>
    public static DateOnly ToLocalDate(DateTimeOffset utcNow) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, EgyptTimeZone).DateTime);

    /// <summary>CSV-1. An instant as Egypt local wall-clock time (date and time of day) - for a file a person reads, such
    /// as a CSV export's timestamps (<c>BuildingBlocks.Web.Csv.CsvFormat</c>).</summary>
    public static DateTime ToLocalTime(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, EgyptTimeZone).DateTime;

    /// <summary>The UTC instant at which <paramref name="localDate"/> begins in Egypt local time -
    /// for a report bound that needs to compare a local calendar date against UTC-stamped rows
    /// (e.g. <c>CreatedAtUtc</c>) without truncating to the wrong day.
    /// <para>
    /// <b>INV-FIX-7/R3:</b> Cairo's spring-forward transition (the last Friday of April - clocks
    /// jump from 23:59 +02 straight to 01:00 +03) means local midnight does not exist on that one
    /// date a year; <see cref="TimeZoneInfo.ConvertTimeToUtc(DateTime, TimeZoneInfo)"/> throws
    /// <see cref="ArgumentException"/> for an invalid local time rather than silently picking a
    /// side. On a spring-forward day this returns the UTC instant for **01:00 local** (the first
    /// valid local time that day), not midnight - every other day is unaffected.
    /// </para>
    /// </summary>
    public static DateTime LocalDayStartUtc(DateOnly localDate) => LocalHourUtc(localDate, 0);

    /// <summary>The UTC instant at which the clock in Egypt shows <paramref name="hour"/> on <paramref name="localDate"/>; 24 is the start of
    /// the next day. An hour that a spring-forward skips is the first valid time after it, as in <see cref="LocalDayStartUtc"/>.</summary>
    public static DateTime LocalHourUtc(DateOnly localDate, int hour)
    {
        DateTime firstValidLocal = DateTime.SpecifyKind(localDate.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified).AddHours(hour);
        while (EgyptTimeZone.IsInvalidTime(firstValidLocal))
        {
            firstValidLocal = firstValidLocal.AddMinutes(1);
        }

        return TimeZoneInfo.ConvertTimeToUtc(firstValidLocal, EgyptTimeZone);
    }
}
