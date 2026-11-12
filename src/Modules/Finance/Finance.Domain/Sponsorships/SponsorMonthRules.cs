using Finance.Domain.Enums;

namespace Finance.Domain.Sponsorships;

/// <summary>SPM: the inputs the month rules need for one Monthly sponsorship - its months, amount history and pauses
/// (already loaded set-based by the caller).</summary>
internal sealed record MonthlyTerms(
    Guid SponsorshipId, SponsorshipStatus Status, DateOnly StartMonth, DateOnly? EndMonth,
    IReadOnlyList<(DateOnly FromMonth, decimal Amount)> Amounts, IReadOnlyList<(DateOnly FromMonth, DateOnly? ToMonth)> Pauses);

/// <summary>SPM: which month a sponsor (or the dashboard) is shown, and why (plan §2).</summary>
internal enum ShownMonthKind : byte
{
    /// <summary>On or before the switch day: the current month.</summary>
    Current = 1,

    /// <summary>After the switch day, the current month not complete: still the current month.</summary>
    Stay = 2,

    /// <summary>After the switch day, the current month complete: the next month.</summary>
    Next = 3,
}

internal sealed record ShownMonth(DateOnly Month, ShownMonthKind Kind, string ReasonAr);

/// <summary>
/// SPM (plan §1, §2): the ONE place for the monthly sponsorship rules - shown month, amount in a month, required, paid,
/// remaining, balance, coverage and the sponsor status pill. Pure: every input (today, the switch day, credits, payments)
/// is passed in, so the rules can be proved for any date. Months are the first day of the month.
/// </summary>
internal static class SponsorMonthRules
{
    public const int DefaultSwitchDay = 20;

    private static readonly string[] MonthsAr =
        ["يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"];

    public static DateOnly MonthOf(DateOnly date) => new(date.Year, date.Month, 1);

    public static string MonthAr(DateOnly month) => $"{MonthsAr[month.Month - 1]} {month.Year}";

    /// <summary>Plan §2. <paramref name="remainingCurrent"/> is the remaining of the CURRENT month (the dashboard's total,
    /// or one sponsor's own).</summary>
    public static ShownMonth Shown(DateOnly today, int switchDay, decimal remainingCurrent)
    {
        DateOnly cur = MonthOf(today);
        if (today.Day > switchDay && remainingCurrent <= 0)
        {
            DateOnly next = cur.AddMonths(1);
            return new ShownMonth(next, ShownMonthKind.Next, $"يُعرض {MonthAr(next)}: {MonthAr(cur)} مكتمل وتجاوزنا يوم {switchDay}");
        }

        if (today.Day > switchDay)
        {
            return new ShownMonth(cur, ShownMonthKind.Stay, $"يبقى {MonthAr(cur)}: تجاوزنا يوم {switchDay} لكن الشهر لم يكتمل");
        }

        return new ShownMonth(cur, ShownMonthKind.Current, $"الشهر الحالي، ويُعرض التالي بعد يوم {switchDay} إذا اكتمل الدفع");
    }

    /// <summary>A Monthly sponsorship counts in <paramref name="month"/> when it is not a Draft, the month is between its
    /// start and (optional) end month, and the month is not paused.</summary>
    public static bool IsActiveIn(MonthlyTerms t, DateOnly month)
    {
        month = MonthOf(month);
        if (t.Status == SponsorshipStatus.Draft || month < t.StartMonth || t.EndMonth is DateOnly end && month > end)
        {
            return false;
        }

        foreach ((DateOnly from, DateOnly? to) in t.Pauses)
        {
            if (month >= from && (to is null || month <= to))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The monthly amount in force in <paramref name="month"/> (0 when not active): the latest amount row whose
    /// FromMonth is on or before the month.</summary>
    public static decimal AmountIn(MonthlyTerms t, DateOnly month)
    {
        if (!IsActiveIn(t, month))
        {
            return 0m;
        }

        month = MonthOf(month);
        decimal amount = 0m;
        DateOnly best = DateOnly.MinValue;
        foreach ((DateOnly from, decimal value) in t.Amounts)
        {
            if (from <= month && from >= best)
            {
                best = from;
                amount = value;
            }
        }

        return amount;
    }

    public static decimal Remaining(decimal required, decimal paid) => Math.Max(required - paid, 0m);

    /// <summary>RVF (arrears carry-forward): how far back the arrears look - 20 years of months, a guard, never a rule.</summary>
    public const int ArrearsMaxMonths = 240;

    /// <summary>RVF: the arrears before <paramref name="month"/> = the remaining of every earlier month from
    /// <paramref name="firstMonth"/> (a month that needs nothing - paused, before a start, after an end - adds 0).</summary>
    public static decimal Arrears(DateOnly firstMonth, DateOnly month, Func<DateOnly, decimal> required, Func<DateOnly, decimal> paid)
    {
        DateOnly m = MonthOf(firstMonth);
        DateOnly stop = MonthOf(month);
        if (stop.AddMonths(-ArrearsMaxMonths) > m)
        {
            m = stop.AddMonths(-ArrearsMaxMonths);
        }

        decimal sum = 0m;
        for (; m < stop; m = m.AddMonths(1))
        {
            sum += Remaining(required(m), paid(m));
        }

        return sum;
    }

    /// <summary>M3: what the month can still take - required minus counted AND pending credits.</summary>
    public static decimal Available(decimal required, decimal counted, decimal pending) => Math.Max(required - counted - pending, 0m);

    /// <summary>KPI «المدفوع» (M5): a sponsor's paid counts at most his required.</summary>
    public static decimal PaidCapped(decimal required, decimal paid) => Math.Min(paid, required);

    /// <summary>
    /// UI spec §1 sponsor status pill: <c>None</c> «لا مطلوب» (required 0), <c>Paid</c> «مدفوع», <c>Partial</c> «جزئي»,
    /// <c>Late</c> «لم يدفع · متأخر» (nothing paid, the month is the current month and today is past the grace day),
    /// <c>Unpaid</c> «لم يدفع بعد».
    /// </summary>
    public static string Status(decimal required, decimal paid, DateOnly month, DateOnly today, int graceDays)
    {
        if (required <= 0)
        {
            return "None";
        }

        if (paid >= required)
        {
            return "Paid";
        }

        if (paid > 0)
        {
            return "Partial";
        }

        return MonthOf(month) == MonthOf(today) && today.Day > graceDays ? "Late" : "Unpaid";
    }

    public static string StatusAr(string status) => status switch
    {
        "None" => "لا مطلوب",
        "Paid" => "مدفوع",
        "Partial" => "جزئي",
        "Late" => "لم يدفع · متأخر",
        _ => "لم يدفع بعد",
    };

    /// <summary>The last day of a month (a Monthly row's legacy <c>EndDate</c>, D-6).</summary>
    public static DateOnly LastDay(DateOnly month) => MonthOf(month).AddMonths(1).AddDays(-1);
}
