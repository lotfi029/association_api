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

    /// <summary>The UTC instant at which <paramref name="localDate"/> begins in Egypt local time -
    /// for a report bound that needs to compare a local calendar date against UTC-stamped rows
    /// (e.g. <c>CreatedAtUtc</c>) without truncating to the wrong day.</summary>
    public static DateTime LocalDayStartUtc(DateOnly localDate) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDate.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified), EgyptTimeZone);
}
