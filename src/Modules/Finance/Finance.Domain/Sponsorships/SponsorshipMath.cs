using Finance.Domain.Enums;

namespace Finance.Domain.Sponsorships;

/// <summary>An installment as the FIFO allocation sees it.</summary>
internal sealed record OpenInstallment(Guid Id, DateOnly PeriodStart, DateOnly DueDate, int SeqNo, decimal Remaining);

/// <summary>
/// D-FIN-16 + BS-A5 (A5): FIFO allocation of a payment over the open installments whose period has STARTED by
/// <paramref name="asOf"/> (the payment's date) - oldest due first (<c>DueDate</c>, then <c>SeqNo</c>), so a partly paid one
/// is filled before the next; partial allowed (FR-35). A future period is never pre-paid. Pure. Returns the parts per
/// installment and what is left over - BS-A5: the rest simply stays income on the account, linked to no period (no credit
/// row, no flag, no message).
/// </summary>
internal static class SponsorshipAllocator
{
    public static (IReadOnlyList<(Guid InstallmentId, decimal Amount)> Parts, decimal Left) Allocate(
        IEnumerable<OpenInstallment> open, decimal amount, DateOnly asOf)
    {
        List<(Guid, decimal)> parts = [];
        decimal left = amount;
        foreach (OpenInstallment i in open.Where(i => i.Remaining > 0 && i.PeriodStart <= asOf).OrderBy(i => i.DueDate).ThenBy(i => i.SeqNo))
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
    decimal Credit, decimal CollectionRate);

/// <summary>
/// FR-34, one function for the detail, the list and the reports - never recomputed elsewhere. Suspended, cancelled and
/// waived installments are not expected (O6); what they already received still counts as received, and as expected-and-met,
/// so <c>Remaining = Expected − Received</c> is exactly the unpaid part of the open installments. BS-A5 (owner decision): for
/// an OPEN-ended sponsorship only the installments whose period has started (<c>PeriodStart ≤ today</c>) count at all - the
/// rolling window ahead is not yet owed; a closed-ended one is unchanged.
/// <list type="bullet">
/// <item>Expected: open installments' expected amounts + the paid part of the others.</item>
/// <item>DueToDate: the same, for installments due on or before today.</item>
/// <item>Received: Σ PaidAmount. Pending: Σ pending payments. Credit: Σ live credit allocations («رصيد دائن»).</item>
/// <item>Overdue (D-FIN-17): open installments with <c>DueDate + graceDays &lt; today</c> and <c>Paid &lt; Expected</c>, by the
/// sponsor's own grace days (O4).</item>
/// <item>Collection rate: Received ÷ DueToDate (0 when nothing is due yet), as a percentage with 2 decimals.</item>
/// </list>
/// </summary>
internal static class SponsorshipTotalsCalculator
{
    public static SponsorshipFigures Compute(
        IReadOnlyCollection<SponsorshipInstallment> all, bool openEnded, decimal pending, decimal credit, int graceDays, DateOnly today)
    {
        IReadOnlyCollection<SponsorshipInstallment> installments = openEnded ? [.. all.Where(i => i.PeriodStart <= today)] : all;
        static decimal Counted(SponsorshipInstallment i) => i.State == InstallmentState.Open ? i.ExpectedAmount : i.PaidAmount;

        decimal expected = installments.Sum(Counted);
        decimal dueToDate = installments.Where(i => i.DueDate <= today).Sum(Counted);
        decimal received = installments.Sum(i => i.PaidAmount);
        List<SponsorshipInstallment> overdue = [.. installments.Where(i => IsOverdue(i, graceDays, today))];
        decimal rate = dueToDate == 0 ? 0 : Math.Round(received * 100 / dueToDate, 2);
        return new SponsorshipFigures(
            expected, dueToDate, received, pending, expected - received, overdue.Sum(i => i.ExpectedAmount - i.PaidAmount), overdue.Count, credit, rate);
    }

    public static bool IsOverdue(SponsorshipInstallment i, int graceDays, DateOnly today) =>
        i.State == InstallmentState.Open && i.PaidAmount < i.ExpectedAmount && i.DueDate.AddDays(graceDays) < today;

    /// <summary>Paid / PartiallyPaid / Unpaid (derived, F0 #6) - or the stored state when it is not Open.</summary>
    public static string PaymentStatus(SponsorshipInstallment i) => i.State switch
    {
        InstallmentState.Open when i.PaidAmount >= i.ExpectedAmount => "Paid",
        InstallmentState.Open when i.PaidAmount > 0 => "PartiallyPaid",
        InstallmentState.Open => "Unpaid",
        _ => i.State.ToString(),
    };
}
