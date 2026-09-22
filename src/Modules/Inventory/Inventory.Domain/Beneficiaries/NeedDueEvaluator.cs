using Inventory.Domain.Enums;

namespace Inventory.Domain.Beneficiaries;

/// <summary>One confirmed distribution of a Need's product to its beneficiary, reduced to the two
/// facts <see cref="NeedDueEvaluator"/> needs - never a <c>DistributionItem</c> reference, so the
/// evaluator stays free of any Infrastructure/Application dependency.</summary>
internal readonly record struct ConfirmedDistributionRecord(DateOnly Date, decimal Quantity);

/// <summary>
/// FR-NED-004. Pure - <c>(need, confirmedDistributions, anchorMode, evaluatedAt) →
/// NeedDueResult?</c>, no <c>DbContext</c>, no clock, no I/O, exactly as <c>AttendanceEvaluator</c>
/// was told the instant it evaluated at rather than reading one itself. Returns <see langword="null"/>
/// when the Need is not currently eligible to be due at all (Paused, Cancelled, Completed, or
/// <paramref name="evaluatedAt"/> outside <c>[StartDate, EndDate]</c>) - a caller distinguishes
/// "not due, zero remaining" from "not evaluable right now" without a separate status check.
/// <para>
/// <b>Signature correction against the plan text.</b> The plan describes the second parameter as
/// "confirmedDistributionsInPeriod" - already filtered to the period. That is circular for
/// <see cref="NeedPeriodAnchor.Rolling"/>: the period boundary itself can depend on which
/// distribution most recently closed a period, so the caller cannot filter to "in period" before
/// asking the evaluator what the period is. This method instead takes every confirmed distribution
/// of the Need's product to its beneficiary (in any order) and does its own filtering internally -
/// still pure, still no I/O, just not pre-filtered by the caller.
/// </para>
/// </summary>
internal static class NeedDueEvaluator
{
    public static NeedDueResult? Evaluate(
        NeedFrequency frequency, DateOnly needStartDate, DateOnly? needEndDate, decimal requiredQuantity, NeedStatus status,
        NeedPeriodAnchor anchor, DateOnly evaluatedAt, IReadOnlyList<ConfirmedDistributionRecord> confirmedDistributions)
    {
        if (status != NeedStatus.Active)
        {
            return null;
        }

        if (evaluatedAt < needStartDate || needEndDate is not null && evaluatedAt > needEndDate.Value)
        {
            return null;
        }

        (DateOnly periodStart, DateOnly? periodEnd) = frequency == NeedFrequency.OneTime
            ? (needStartDate, needEndDate)
            : anchor == NeedPeriodAnchor.Calendar
                ? CalendarPeriod(frequency, needStartDate, evaluatedAt)
                : RollingPeriod(frequency, needStartDate, evaluatedAt, confirmedDistributions);

        decimal issued = confirmedDistributions
            .Where(d => d.Date >= periodStart && (periodEnd is null || d.Date <= periodEnd.Value))
            .Sum(d => d.Quantity);

        decimal remaining = Math.Max(0, requiredQuantity - issued);
        return new NeedDueResult(periodStart, periodEnd, requiredQuantity, issued, remaining);
    }

    /// <summary>Calendar mode: <paramref name="evaluatedAt"/>'s own calendar week/month/quarter,
    /// clamped so the very first period never starts before <paramref name="needStartDate"/> - a
    /// Monthly need starting 2026-03-14 is due once in each calendar month from March onward, not
    /// from the 1st of March (FR-NED-004's own example).</summary>
    private static (DateOnly Start, DateOnly? End) CalendarPeriod(NeedFrequency frequency, DateOnly needStartDate, DateOnly evaluatedAt)
    {
        (DateOnly start, DateOnly end) = frequency switch
        {
            NeedFrequency.Weekly => WeekOf(evaluatedAt),
            NeedFrequency.Monthly => MonthOf(evaluatedAt),
            NeedFrequency.Quarterly => QuarterOf(evaluatedAt),
            _ => throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "Not a recurring frequency."),
        };

        return (start < needStartDate ? needStartDate : start, end);
    }

    /// <summary>Rolling mode: a fixed-length window anchored on <paramref name="needStartDate"/>,
    /// NOT snapped to calendar boundaries - rolled forward one whole period at a time until
    /// <paramref name="evaluatedAt"/> falls inside one. A period that closes with a confirmed
    /// distribution inside it anchors the next period the day after that distribution (FR-NED-004's
    /// own wording); a period that closes with none anchors the next one on simple elapsed time
    /// instead, since there is nothing else to anchor it on. Because a period's own length is never
    /// calendar-clipped here, it can straddle a month end the way a Calendar period never can - the
    /// exit table's own case ("a distribution on the 31st and one on the 1st are ... one [period]
    /// under Rolling"): if the Need did not start on the 1st, its rolling window doesn't either, so
    /// both dates can land inside the same window even though they sit in different calendar
    /// months.</summary>
    private static (DateOnly Start, DateOnly? End) RollingPeriod(
        NeedFrequency frequency, DateOnly needStartDate, DateOnly evaluatedAt, IReadOnlyList<ConfirmedDistributionRecord> confirmedDistributions)
    {
        DateOnly periodStart = needStartDate;

        while (true)
        {
            DateOnly periodEnd = AddFrequency(periodStart, frequency).AddDays(-1);
            if (evaluatedAt <= periodEnd)
            {
                return (periodStart, periodEnd);
            }

            DateOnly? lastDistributionInPeriod = confirmedDistributions
                .Where(d => d.Date >= periodStart && d.Date <= periodEnd)
                .Select(d => (DateOnly?)d.Date)
                .Max();

            periodStart = lastDistributionInPeriod is not null ? lastDistributionInPeriod.Value.AddDays(1) : AddFrequency(periodStart, frequency);
        }
    }

    private static DateOnly AddFrequency(DateOnly date, NeedFrequency frequency) => frequency switch
    {
        NeedFrequency.Weekly => date.AddDays(7),
        NeedFrequency.Monthly => date.AddMonths(1),
        NeedFrequency.Quarterly => date.AddMonths(3),
        _ => throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "Not a recurring frequency."),
    };

    private static (DateOnly Start, DateOnly End) WeekOf(DateOnly date)
    {
        DateOnly monday = date.AddDays(-((7 + (int)date.DayOfWeek - (int)DayOfWeek.Monday) % 7));
        return (monday, monday.AddDays(6));
    }

    private static (DateOnly Start, DateOnly End) MonthOf(DateOnly date)
    {
        DateOnly start = new(date.Year, date.Month, 1);
        return (start, start.AddMonths(1).AddDays(-1));
    }

    private static (DateOnly Start, DateOnly End) QuarterOf(DateOnly date)
    {
        int quarterStartMonth = (date.Month - 1) / 3 * 3 + 1;
        DateOnly start = new(date.Year, quarterStartMonth, 1);
        return (start, start.AddMonths(3).AddDays(-1));
    }
}
