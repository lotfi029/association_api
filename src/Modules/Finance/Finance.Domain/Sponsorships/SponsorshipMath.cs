using Finance.Domain.Enums;

namespace Finance.Domain.Sponsorships;

/// <summary>An installment as the FIFO allocation sees it.</summary>
internal sealed record OpenInstallment(Guid Id, DateOnly PeriodStart, DateOnly DueDate, int SeqNo, decimal Remaining);

/// <summary>
/// D-FIN-16 + BS-A9 (owner decision D1, replacing BS-A5's "started periods only"): FIFO allocation of a payment over EVERY
/// open installment with something left to pay - oldest due first (<c>DueDate</c>, then <c>SeqNo</c>), so the started
/// months are filled first and the coming months after them (an advance payment); partial allowed (FR-35). Pure. Returns the
/// parts per installment and what is left over beyond the whole generated schedule - it stays plain income on the account,
/// linked to no period (no credit row, no flag). Allocation is bookkeeping for the month status only: the money never moves
/// (D7). The future-date rule (a payment dated after today) lives in the record handler, not here.
/// </summary>
internal static class SponsorshipAllocator
{
    public static (IReadOnlyList<(Guid InstallmentId, decimal Amount)> Parts, decimal Left) Allocate(
        IEnumerable<OpenInstallment> open, decimal amount)
    {
        List<(Guid, decimal)> parts = [];
        decimal left = amount;
        foreach (OpenInstallment i in open.Where(i => i.Remaining > 0).OrderBy(i => i.DueDate).ThenBy(i => i.SeqNo))
        {
            if (left <= 0)
            {
                break;
            }

            decimal take = Math.Min(left, i.Remaining);
            parts.Add((i.Id, take));
            left -= take;
        }

        return (parts, left);
    }
}

/// <summary>The totals of one sponsorship (FR-34), before they are a contract.</summary>
internal sealed record SponsorshipFigures(
    decimal Expected, decimal DueToDate, decimal Received, decimal Pending, decimal Remaining, decimal Overdue, int OverdueCount,
    decimal Credit, decimal CollectionRate, decimal Advance, decimal PaidToDate);

/// <summary>
/// FR-34, one function for the detail, the list and the reports - never recomputed elsewhere. Suspended, cancelled and
/// waived installments are not expected (O6); what they already received still counts as expected-and-met. The COUNTED rows
/// are every installment of a closed-ended sponsorship, and only the started ones (<c>PeriodStart ≤ today</c>) of an
/// open-ended one (BS-A5: the rolling window ahead is not yet owed).
/// <list type="bullet">
/// <item>Expected: Σ over the counted rows (an open row's expected amount, another row's paid part).</item>
/// <item>DueToDate: the same, for counted rows due on or before today.</item>
/// <item>Received: Σ PaidAmount of EVERY row, advance included (BS-A9). Pending: Σ pending payments. Credit: Σ live credit
/// allocations (history, BS-A5).</item>
/// <item>Remaining (BS-A9/P1): Σ (Expected − Paid) over the same counted rows - an advance never makes it negative, and a
/// closed-ended sponsorship's prepaid future months are not "remaining".</item>
/// <item>Advance (BS-A9): Σ PaidAmount on this sponsorship's own rows whose period has not started («مدفوع مقدمًا»).</item>
/// <item>Overdue: <see cref="IsOverdue"/> - the ONE late rule (D1).</item>
/// <item>PaidToDate / Collection rate (P1): Σ Paid on counted rows due on or before today, and that ÷ DueToDate - never
/// above 100 %.</item>
/// </list>
/// </summary>
internal static class SponsorshipTotalsCalculator
{
    public static SponsorshipFigures Compute(
        IReadOnlyCollection<SponsorshipInstallment> all, bool openEnded, decimal pending, decimal credit, int graceDays, DateOnly today)
    {
        IReadOnlyCollection<SponsorshipInstallment> counted = openEnded ? [.. all.Where(i => i.PeriodStart <= today)] : all;
        static decimal Counted(SponsorshipInstallment i) => i.State == InstallmentState.Open ? i.ExpectedAmount : i.PaidAmount;

        decimal expected = counted.Sum(Counted);
        List<SponsorshipInstallment> due = [.. counted.Where(i => i.DueDate <= today)];
        decimal dueToDate = due.Sum(Counted);
        decimal received = all.Sum(i => i.PaidAmount);
        decimal remaining = counted.Sum(i => Counted(i) - i.PaidAmount);
        decimal advance = all.Where(i => i.PeriodStart > today).Sum(i => i.PaidAmount);
        List<SponsorshipInstallment> overdue = [.. counted.Where(i => IsOverdue(i, graceDays, today))];
        decimal paidToDate = due.Sum(i => i.PaidAmount);
        decimal rate = Rate(paidToDate, dueToDate);
        return new SponsorshipFigures(
            expected, dueToDate, received, pending, remaining, overdue.Sum(i => i.ExpectedAmount - i.PaidAmount), overdue.Count, credit, rate, advance,
            paidToDate);
    }

    /// <summary>The collection rate (P1): paid on the rows due so far ÷ what was due so far, a percentage with 2 decimals
    /// (0 when nothing is due yet). A group of sponsorships sums both sides first.</summary>
    public static decimal Rate(decimal paidToDate, decimal dueToDate) => dueToDate == 0 ? 0 : Math.Round(paidToDate * 100 / dueToDate, 2);

    /// <summary>BS-A9 (owner decision D1, P8): THE late rule, the only copy. An installment is late only when its period
    /// has started, its due date plus the sponsor's grace days (default 0 - late from day 1) is today or earlier, and it is
    /// not fully paid. A future month - or one paid in advance - is never late.</summary>
    public static bool IsOverdue(SponsorshipInstallment i, int graceDays, DateOnly today) =>
        i.State == InstallmentState.Open && i.PeriodStart <= today && i.DueDate.AddDays(graceDays) <= today && i.PaidAmount < i.ExpectedAmount;

    /// <summary>RD2 (redesign v2, P6/M5): THIS calendar month's status of a sponsorship, from its installments due in the
    /// month (Open ones; the stored state otherwise): <c>None</c> (nothing due this month), <c>Late</c> (any of them late by
    /// <see cref="IsOverdue"/>), <c>Paid</c> (all paid), <c>Partial</c> (some money paid) or <c>Due</c>. One rule for every
    /// list that carries <c>ThisMonthStatus</c>; the caller already holds the installments (no extra query).</summary>
    public static string ThisMonthStatus(IReadOnlyCollection<SponsorshipInstallment> installments, int graceDays, DateOnly today)
    {
        DateOnly start = new(today.Year, today.Month, 1);
        DateOnly end = start.AddMonths(1).AddDays(-1);
        List<SponsorshipInstallment> due = [.. installments.Where(i => i.State == InstallmentState.Open && i.DueDate >= start && i.DueDate <= end)];
        if (due.Count == 0)
        {
            return "None";
        }

        if (due.Any(i => IsOverdue(i, graceDays, today)))
        {
            return "Late";
        }

        if (due.All(i => i.PaidAmount >= i.ExpectedAmount))
        {
            return "Paid";
        }

        return due.Any(i => i.PaidAmount > 0) ? "Partial" : "Due";
    }

    /// <summary>Paid / PartiallyPaid / Unpaid (derived, F0 #6) - or the stored state when it is not Open.</summary>
    public static string PaymentStatus(SponsorshipInstallment i) => i.State switch
    {
        InstallmentState.Open when i.PaidAmount >= i.ExpectedAmount => "Paid",
        InstallmentState.Open when i.PaidAmount > 0 => "PartiallyPaid",
        InstallmentState.Open => "Unpaid",
        _ => i.State.ToString(),
    };
}
