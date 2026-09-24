using BuildingBlocks;

namespace Hr.Application.Features.Leaves;

/// <summary>
/// FIX-8. One shared "what is today, locally" for the whole leave feature - pulled out of
/// <see cref="CancelLeaveHandler"/>, which was the only caller evaluating "already started" in
/// Egypt local time; <see cref="GetLeaveSummaryHandler"/> and
/// <see cref="GetEmployeeLeaveBalancesHandler"/> instead derived <c>today</c>/<c>year</c>/
/// <c>monthStart</c> from a plain <c>DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime)</c>
/// - UTC, not local.
/// <para>
/// <b>Why UTC is wrong here, carried over from <c>CancelLeaveHandler</c>'s own original reasoning
/// (C10):</b> Egypt is UTC+2 (winter) / UTC+3 (summer), always AHEAD of UTC, so the calendar date
/// rolls over locally 2-3 hours before it rolls over in UTC. A plain UTC-derived <c>today</c>
/// compared against a local calendar date (every <c>LeaveRequest.StartDate</c> is a plain
/// <see cref="DateOnly"/>, with no timezone of its own - it IS the local calendar date the
/// employee picked) has a 2-3 hour window, every single night, where UTC still reports yesterday
/// while Cairo has already rolled over to today.
/// </para>
/// <para>
/// <b>The concrete bug this fixes:</b> between 22:00 and 00:00 UTC on the last day of a month (or
/// of December), <see cref="GetLeaveSummaryHandler"/>/<see cref="GetEmployeeLeaveBalancesHandler"/>
/// used to compute <c>monthStart</c>/<c>year</c> from the OLD month/year (UTC has not rolled over
/// yet), while <see cref="LeavePolicyValidation.ValidateHourlyAsync"/>/<c>ValidateAnnualAsync</c>
/// (unaffected by this fix - they always derived their window from the REQUEST's own
/// <c>StartDate</c>, already a local calendar date, never from a clock) would validate a
/// same-instant request against the NEW month/year. A monthly-hours report and the cap rejecting
/// the very next request could disagree about which month it even was.
/// </para>
/// <para>
/// <b>INV-FIX-4/B7:</b> the Egypt-local-time logic itself moved to
/// <see cref="BuildingBlocks.OrganizationCalendar"/> - Inventory's own reports and "as of today"
/// call sites need the identical calculation, and duplicating it a second time would be the same
/// class of mistake N0 already ruled out for <c>EgyptianNationalId</c>. This type is kept as a
/// thin delegating alias so every existing call site in the leave feature is unchanged.
/// </para>
/// </summary>
internal static class LeaveCalendar
{
    /// <summary>Today's date in Egypt local time, derived from <paramref name="timeProvider"/> -
    /// the single call site every leave-period computation in this feature should route through.</summary>
    public static DateOnly Today(TimeProvider timeProvider) => OrganizationCalendar.Today(timeProvider);

    /// <summary>Converts an already-obtained UTC instant to its Egypt local calendar date - for a
    /// caller (like <see cref="CancelLeaveHandler"/>) that also needs the same <c>DateTimeOffset</c>
    /// for something else (e.g. passing <c>now</c> to a domain method), so it is not fetched twice.</summary>
    public static DateOnly ToLocalDate(DateTimeOffset utcNow) => OrganizationCalendar.ToLocalDate(utcNow);
}
