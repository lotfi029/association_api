using Finance.Domain.Enums;
using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Sponsorships;

/// <summary>One period of a schedule, before it is an entity.</summary>
internal sealed record SchedulePeriod(int SeqNo, DateOnly PeriodStart, DateOnly PeriodEnd, DateOnly DueDate, decimal ExpectedAmount);

/// <summary>
/// D-FIN-15: the whole schedule of a sponsorship, generated at activation - pure, no clock, no database.
/// <list type="bullet">
/// <item>Period <c>i</c> starts at <c>start + i × (count × unit)</c>, computed from the ANCHOR every time, never step by step.
/// A month-based period therefore clamps to the month's last day and returns to the anchor's day when it can: monthly from
/// 31 Jan → 28/29 Feb → 31 Mar → 30 Apr; yearly from 29 Feb → 28 Feb in a common year, 29 Feb again in a leap year
/// (<see cref="DateOnly.AddMonths"/>/<see cref="DateOnly.AddYears"/> clamp exactly so).</item>
/// <item>A period ends the day before the next one starts, and never after the sponsorship's end date; periods stop at the
/// first start after the end date.</item>
/// <item>A period is due on its first day (paid in advance). Every period expects the full amount, the last (possibly
/// shorter) one included - the sponsor commits per period (F5 decision; no pro-rating).</item>
/// <item>At most <see cref="Sponsorship.MaxInstallments"/> (600) periods; more is refused by the caller.</item>
/// </list>
/// </summary>
internal static class SponsorshipScheduleBuilder
{
    /// <summary>The unit and count a preset means; <c>Custom</c> keeps the caller's own.</summary>
    public static (IntervalUnit Unit, int Count) Interval(SponsorshipPreset preset, IntervalUnit customUnit, int customCount) => preset switch
    {
        SponsorshipPreset.Weekly => (IntervalUnit.Week, 1),
        SponsorshipPreset.Monthly => (IntervalUnit.Month, 1),
        SponsorshipPreset.Quarterly => (IntervalUnit.Month, 3),
        SponsorshipPreset.SemiAnnual => (IntervalUnit.Month, 6),
        SponsorshipPreset.Yearly => (IntervalUnit.Year, 1),
        _ => (customUnit, customCount),
    };

    /// <summary>The start of period <paramref name="index"/> (0-based), from the anchor.</summary>
    public static Result<DateOnly> StartOf(DateOnly anchor, IntervalUnit unit, int count, int index) => unit switch
    {
        IntervalUnit.Day => anchor.AddDays(index * count),
        IntervalUnit.Week => anchor.AddDays(7 * index * count),
        IntervalUnit.Month => anchor.AddMonths(index * count),
        IntervalUnit.Year => anchor.AddYears(index * count),
        _ => DomainErrors.ValueOutOfRange,
    };

    /// <summary>The periods from <paramref name="firstIndex"/> on (0 for a new schedule; an Amend that extends the end date
    /// continues after the last existing one). Returns more than <see cref="Sponsorship.MaxInstallments"/> rows only to let
    /// the caller detect the overflow; it stops one past the limit.</summary>
    public static Result<IReadOnlyList<SchedulePeriod>> Build(
        DateOnly anchor, DateOnly endDate, IntervalUnit unit, int count, decimal amount, int firstIndex = 0, int firstSeqNo = 1)
    {
        if (count < 1 || !Enum.IsDefined(unit))
        {
            return DomainErrors.ValueOutOfRange;
        }

        List<SchedulePeriod> periods = [];
        for (int i = firstIndex; ; i++)
        {
            DateOnly start = StartOf(anchor, unit, count, i).Value; // unit checked above
            if (start > endDate || periods.Count > Sponsorship.MaxInstallments)
            {
                break;
            }

            DateOnly nextStart = StartOf(anchor, unit, count, i + 1).Value;
            DateOnly end = nextStart.AddDays(-1) < endDate ? nextStart.AddDays(-1) : endDate;
            periods.Add(new SchedulePeriod(firstSeqNo + periods.Count, start, end, start, amount));
        }

        return periods;
    }

    /// <summary>BS-A5 (A4): the rolling window of an OPEN-ended sponsorship - every period from <paramref name="firstIndex"/> on
    /// whose start is on or before <paramref name="horizon"/> (the caller passes today + 12 months). Same anchor arithmetic
    /// and due date as <see cref="Build"/>; a period ends the day before the next one starts (there is no end date to clamp
    /// to). No 600 cap - the window bounds it (at most 366 periods ahead for a daily one).</summary>
    public static Result<IReadOnlyList<SchedulePeriod>> BuildRolling(
        DateOnly anchor, DateOnly horizon, IntervalUnit unit, int count, decimal amount, int firstIndex, int firstSeqNo)
    {
        if (count < 1 || !Enum.IsDefined(unit))
        {
            return DomainErrors.ValueOutOfRange;
        }

        List<SchedulePeriod> periods = [];
        for (int i = firstIndex; ; i++)
        {
            DateOnly start = StartOf(anchor, unit, count, i).Value; // unit checked above
            if (start > horizon)
            {
                break;
            }

            DateOnly end = StartOf(anchor, unit, count, i + 1).Value.AddDays(-1);
            periods.Add(new SchedulePeriod(firstSeqNo + periods.Count, start, end, start, amount));
        }

        return periods;
    }

    /// <summary>BS-A5: how far ahead an open-ended schedule reaches - periods starting on or before today + 12 months.</summary>
    public static DateOnly RollingHorizon(DateOnly today) => today.AddMonths(12);
}
