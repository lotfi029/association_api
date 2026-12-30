using Finance.Domain.Enums;
using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Loans;

internal sealed record LoanTermsResult(decimal NetDue, decimal DiscountAmount, decimal Installment, decimal LastInstallment);

/// <summary>One schedule row as <see cref="LoanMath"/> reads it.</summary>
internal sealed record LoanScheduleRow(int SeqNo, DateOnly DueDate, decimal Amount, decimal PaidAmount);

/// <summary>What <see cref="LoanMath.Compute"/> needs of a loan - the copied terms, the stored state and the totals.</summary>
internal sealed record LoanTermsInput(
    decimal NetDue, int Count, decimal Installment, decimal LastInstallment, DateOnly ExecutionDate, LoanStatus Status,
    decimal Collected, decimal WrittenOff);

/// <summary>The sheet's columns (FINANCE-R2-ANALYSIS §3.1, letters as in the sheet).</summary>
internal sealed record LoanFigures(
    decimal Collected, decimal Remaining, int PaidCount, int RemainingCount, decimal PaymentRatio, int DueToDate, int Late,
    int RequiredThisMonth, decimal AmountThisMonth, decimal PaidThisMonth, DateOnly? FirstUnpaid, DateOnly LastInstallmentDate,
    LoanDisplayStatus DisplayStatus);

/// <summary>One installment to collect now (<see cref="LoanMath.DueNow"/>).</summary>
internal sealed record LoanInstallmentDue(int SeqNo, DateOnly DueDate, bool IsLate);

/// <summary>One installment a collection would touch, oldest first. <see cref="PaidBefore"/> (R2-FIX-1, I-5) is what the
/// installment already had before this collection.</summary>
internal sealed record CoverageLine(int SeqNo, decimal Applied, bool Completes, decimal PaidBefore);

internal sealed record CoverageResult(IReadOnlyList<CoverageLine> Lines, int InstallmentsLeftAfter, decimal RemainingAfter, decimal Unapplied);

/// <summary>
/// Rev. 2 §2 (D-R2-11): the association's loan sheet as pure functions - no clock, no database; <c>today</c> and the
/// grace days are passed in. Excel ROUND is <see cref="MidpointRounding.AwayFromZero"/>; EDATE is
/// the month step (<see cref="DateOnly.AddMonths"/> clamps 31 Jan to the
/// end of February). The system fixes of the sheet are applied (I-1: paid count by amount; I-2: paid in full by
/// balance; I-3: the last installment absorbs the rounding).
/// </summary>
internal static class LoanMath
{
    public const decimal MaxAmount = 100_000_000m;
    public const int MaxMonths = 120;

    /// <summary>SR-5.11: an amount further than this from the scheduled installment is saved with a review flag.</summary>
    public const decimal ReviewTolerance = 0.50m;

    public static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static bool IsNationalId(string? value) => value is { Length: 14 } && value.All(char.IsAsciiDigit);

    /// <summary>SR-5.3 / I-3: net due = ROUND(value × (1 − rate), 2); installment = ROUND(net ÷ months, 2); the last
    /// installment = net − installment × (months − 1).</summary>
    public static Result<LoanTermsResult> Terms(decimal amount, decimal discountRate, int months)
    {
        if (amount <= 0 || amount > MaxAmount)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (discountRate is < 0 or > 1)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (months is < 1 or > MaxMonths)
        {
            return DomainErrors.ValueOutOfRange;
        }

        decimal netDue = Round2(amount * (1 - discountRate));
        decimal installment = Round2(netDue / months);
        decimal last = netDue - installment * (months - 1);
        if (netDue <= 0 || last <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new LoanTermsResult(netDue, amount - netDue, installment, last);
    }

    /// <summary>DATEDIF(start, end, "m"): whole months, minus one when the end day is before the start day.</summary>
    public static int MonthsDatedif(DateOnly start, DateOnly end)
    {
        int months = (end.Year - start.Year) * 12 + end.Month - start.Month;
        if (end.Day < start.Day)
        {
            months--;
        }

        return Math.Max(0, months);
    }

    public static DateOnly AddMonthsClamped(DateOnly date, int months) =>
        date.AddMonths(months); // StartOf's month arm, exactly (EDATE clamp)

    public static LoanFigures Compute(LoanTermsInput t, IReadOnlyList<LoanScheduleRow> installments, decimal paidThisMonth, DateOnly today, int graceDays)
    {
        IReadOnlyList<LoanScheduleRow> rows = installments.Count > 0
            ? [.. installments.OrderBy(i => i.SeqNo)]
            : [.. LoanScheduleBuilder.Build(t.ExecutionDate, t.Count, t.Installment, t.LastInstallment).Select(s => new LoanScheduleRow(s.SeqNo, s.DueDate, s.Amount, 0))];

        DateOnly p = t.ExecutionDate;
        int m = t.Count;
        decimal s = t.Collected;
        decimal remaining = Math.Max(0m, Round2(t.NetDue - s - t.WrittenOff));
        int q = 0;
        foreach (LoanScheduleRow row in rows)
        {
            if (row.PaidAmount != row.Amount)
            {
                break;
            }

            q++;
        }

        DateOnly graceDate = today.AddDays(-graceDays);
        int dueToDate = graceDate <= p ? 0 : Math.Min(m, MonthsDatedif(p, graceDate));
        int late = Math.Max(0, dueToDate - q);
        int calendarMonths = (today.Year - p.Year) * 12 + today.Month - p.Month;
        int requiredThisMonth = Math.Max(0, Math.Min(m, calendarMonths) - q);
        decimal amountThisMonth = Math.Min(remaining, requiredThisMonth * t.Installment);
        DateOnly? firstUnpaid = remaining > 0 && q < rows.Count ? rows[q].DueDate : null;
        decimal ratio = t.NetDue > 0 ? Math.Round(s / t.NetDue, 4, MidpointRounding.AwayFromZero) : 0;

        LoanDisplayStatus status = t.Status switch
        {
            LoanStatus.WrittenOff => LoanDisplayStatus.WrittenOff,
            LoanStatus.Cancelled => LoanDisplayStatus.Cancelled,
            LoanStatus.Draft or LoanStatus.AwaitingApproval or LoanStatus.PayoutPending => LoanDisplayStatus.NotStarted,
            _ when remaining == 0 => LoanDisplayStatus.Paid,
            _ when late > 0 => LoanDisplayStatus.Late,
            _ when p > today => LoanDisplayStatus.NotStarted,
            _ => LoanDisplayStatus.Regular,
        };

        return new LoanFigures(
            s, remaining, q, m - q, ratio, dueToDate, late, requiredThisMonth, amountThisMonth, paidThisMonth, firstUnpaid,
            AddMonthsClamped(p, m), status);
    }

    /// <summary>The installments to collect now, oldest first: the late ones (<see cref="LoanFigures.Late"/>, which knows the grace days), and
    /// those due within <paramref name="soonDays"/> or already due. Only an active loan is collected.</summary>
    public static IReadOnlyList<LoanInstallmentDue> DueNow(LoanStatus status, LoanFigures figures, IReadOnlyList<LoanScheduleRow> installments, DateOnly today, int soonDays) =>
        status != LoanStatus.Active || figures.Remaining == 0 ? [] :
        [
            .. installments.OrderBy(i => i.SeqNo).Skip(figures.PaidCount)
                .Select((row, i) => new LoanInstallmentDue(row.SeqNo, row.DueDate, i < figures.Late))
                .Where(row => row.IsLate || row.DueDate <= today.AddDays(soonDays)),
        ];

    /// <summary>Walks the open installments oldest first (DueDate, SeqNo) with <paramref name="amount"/> - the preview of
    /// a collection and the plan of its allocation are the same walk.</summary>
    public static CoverageResult Coverage(IReadOnlyList<LoanScheduleRow> installments, decimal amount, decimal remainingBefore)
    {
        var lines = new List<CoverageLine>();
        decimal left = amount;
        int openAfter = 0;
        foreach (LoanScheduleRow row in installments.OrderBy(i => i.DueDate).ThenBy(i => i.SeqNo))
        {
            decimal open = row.Amount - row.PaidAmount;
            if (open <= 0)
            {
                continue;
            }

            if (left <= 0)
            {
                openAfter++;
                continue;
            }

            decimal applied = Math.Min(open, left);
            left -= applied;
            bool completes = applied == open;
            lines.Add(new CoverageLine(row.SeqNo, applied, completes, row.PaidAmount));
            if (!completes)
            {
                openAfter++;
            }
        }

        return new CoverageResult(lines, openAfter, Math.Max(0m, remainingBefore - (amount - left)), left);
    }

    /// <summary>The Arabic coverage sentence of SR-5.11, e.g. «يغطي القسط 5 كاملًا و 300 من القسط 6». R2-FIX-1 (I-5): a
    /// line that completes an installment already partly paid reads «باقي القسط 5 (600)», never «كاملًا».</summary>
    public static string CoverageSentence(IReadOnlyList<CoverageLine> lines)
    {
        if (lines.Count == 0)
        {
            return "لا يغطي أي قسط";
        }

        static string Money(decimal value) => value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        IEnumerable<string> parts = lines.Select(l => l switch
        {
            { Completes: true, PaidBefore: > 0 } => $"باقي القسط {l.SeqNo} ({Money(l.Applied)})",
            { Completes: true } => $"القسط {l.SeqNo} كاملًا",
            _ => $"{Money(l.Applied)} من القسط {l.SeqNo}",
        });
        return "يغطي " + string.Join(" و ", parts);
    }
}

/// <summary>Rev. 2 §2: installment k = 1…M is due on EDATE(P, k); every amount is N except the last, which is Last.</summary>
internal static class LoanScheduleBuilder
{
    public static IReadOnlyList<(int SeqNo, DateOnly DueDate, decimal Amount)> Build(DateOnly executionDate, int count, decimal installment, decimal last) =>
        [.. Enumerable.Range(1, count).Select(k => (k, LoanMath.AddMonthsClamped(executionDate, k), k == count ? last : installment))];
}
