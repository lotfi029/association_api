using Hr.Domain.Enums;
using Hr.Domain.Scheduling;

namespace Hr.Domain;

/// <summary>
/// FR-LVE-008: a leave's day count excludes non-working days. Ported unchanged from Association -
/// it already took a precomputed <see cref="WorkingDayResult"/> per date rather than resolving
/// them itself, because <c>Hr.Domain</c> may reference nothing but <c>SharedKernel</c>. The
/// per-date resolution (<see cref="WorkingDayPolicy.ResolveRange"/>) happens in the handler (H15),
/// one range, before this is invoked.
/// </summary>
internal static class LeaveBalanceCalculator
{
    /// <summary>
    /// Full-day: one point per date in <paramref name="startDate"/>..<paramref name="endDate"/>
    /// (inclusive) whose <see cref="WorkingDayResult.Reason"/> is
    /// <see cref="WorkingDayReason.Working"/>. Half-day: 0.5 when the single date is a working
    /// day, 0 otherwise - <paramref name="startDate"/> equalling <paramref name="endDate"/> for a
    /// half-day request is <see cref="Leave.Create"/>'s own invariant, not re-checked here.
    /// </summary>
    public static decimal CalculateTotalDays(
        DateOnly startDate, DateOnly endDate, HalfDay halfDay,
        IReadOnlyDictionary<DateOnly, WorkingDayResult> workingDays)
    {
        if (halfDay != HalfDay.None)
        {
            return IsWorking(startDate, workingDays) ? 0.5m : 0m;
        }

        decimal total = 0m;
        for (DateOnly date = startDate; date <= endDate; date = date.AddDays(1))
        {
            if (IsWorking(date, workingDays))
            {
                total += 1m;
            }
        }

        return total;
    }

    /// <summary>
    /// A missing key is a caller contract violation, not a non-working day. The one caller
    /// builds the dictionary by looping the exact same range this method walks, so absence means
    /// the loop and the walk disagree - a bug, and one that must not be able to express itself as
    /// free leave: treating a missing date as non-working once meant approved leave consumed no
    /// balance at all, silently, because zero is a perfectly ordinary number of days.
    /// </summary>
    private static bool IsWorking(DateOnly date, IReadOnlyDictionary<DateOnly, WorkingDayResult> workingDays)
    {
        if (!workingDays.TryGetValue(date, out WorkingDayResult? result))
        {
            throw new ArgumentException(
                $"No working-day result supplied for {date:yyyy-MM-dd}. Every date in the leave's range must be "
                + "resolved before the balance is calculated; a missing date must never be counted as non-working.",
                nameof(workingDays));
        }

        return result.Reason == WorkingDayReason.Working;
    }

    /// <summary>
    /// How many of ONE leave's days fall in <paramref name="year"/>. A leave straddling
    /// 31 December splits its debit by year - <c>Leave</c> has one <see cref="Leave.TotalDays"/>
    /// and no <c>Year</c> column, so a raw sum would over-count in BOTH years. When the leave's
    /// whole range already sits inside <paramref name="year"/>, this returns
    /// <paramref name="totalDays"/> untouched - no resolver calls, the common case. Only a leave
    /// straddling the boundary needs <paramref name="workingDaysInSubRange"/>, which the caller
    /// precomputes for exactly the sub-range <see cref="ClampToYear"/> names.
    /// </summary>
    public static decimal DaysInYear(
        DateOnly startDate, DateOnly endDate, HalfDay halfDay, decimal totalDays, int year,
        IReadOnlyDictionary<DateOnly, WorkingDayResult>? workingDaysInSubRange)
    {
        if (startDate.Year == year && endDate.Year == year)
        {
            return totalDays;
        }

        (DateOnly subStart, DateOnly subEnd) = ClampToYear(startDate, endDate, year);
        if (subStart > subEnd)
        {
            return 0m; // this leave does not touch `year` at all
        }

        if (workingDaysInSubRange is null)
        {
            throw new ArgumentNullException(
                nameof(workingDaysInSubRange), "A leave straddling a year boundary needs its sub-range's working-day map.");
        }

        return CalculateTotalDays(subStart, subEnd, halfDay, workingDaysInSubRange);
    }

    /// <summary>The sub-range of a leave that falls within <paramref name="year"/> - the caller
    /// resolves working days for exactly this range before calling <see cref="DaysInYear"/> on a
    /// straddling leave. <c>Start &gt; End</c> in the result means the leave does not touch this
    /// year at all.</summary>
    public static (DateOnly Start, DateOnly End) ClampToYear(DateOnly startDate, DateOnly endDate, int year)
    {
        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);
        DateOnly clampedStart = startDate < yearStart ? yearStart : startDate;
        DateOnly clampedEnd = endDate > yearEnd ? yearEnd : endDate;
        return (clampedStart, clampedEnd);
    }
}
