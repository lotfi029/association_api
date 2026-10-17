using Finance.Domain.Sponsorships;

namespace Finance.Infrastructure.Sponsorships;

/// <summary>
/// BS-A5 (A4, R2): the ONE place that grows an open-ended sponsorship's rolling schedule - every period whose start is on
/// or before today + 12 months (<see cref="SponsorshipScheduleBuilder.RollingHorizon"/>), continuing the anchor index and
/// <c>SeqNo</c> after the last row ever generated, at the sponsorship's current amount. Idempotent: a window already
/// reached adds nothing. A closed-ended sponsorship (an <c>EndDate</c>) is never touched.
/// <para>
/// Called in the caller's transaction, with the sponsorship row and its installments already locked (<c>FOR UPDATE</c>,
/// sponsorship then installments by id - the payment approval's order): by Activate, Resume, Amend (a new amount reaches
/// the rows it generates) and the daily <see cref="SponsorshipScheduleJob"/>. <paramref name="installments"/> is every row
/// of the sponsorship, tracked; the new rows are added to it and to the context.
/// </para>
/// </summary>
internal static class SponsorshipScheduleExtender
{
    public static int Extend(FinanceDbContext db, Sponsorship sponsorship, List<SponsorshipInstallment> installments, DateOnly today)
    {
        if (sponsorship.EndDate is not null)
        {
            return 0;
        }

        // Rows are generated in index order and never deleted, so the next index is the row count and SeqNo runs 1..n.
        int generated = installments.Count;
        IReadOnlyList<SchedulePeriod> periods = SponsorshipScheduleBuilder.BuildRolling(
            sponsorship.StartDate, SponsorshipScheduleBuilder.RollingHorizon(today), sponsorship.IntervalUnit, sponsorship.IntervalCount,
            sponsorship.Amount, firstIndex: generated, firstSeqNo: generated + 1);

        foreach (SchedulePeriod p in periods)
        {
            var installment = SponsorshipInstallment.Create(sponsorship.Id, p.SeqNo, p.PeriodStart, p.PeriodEnd, p.DueDate, p.ExpectedAmount);
            db.SponsorshipInstallments.Add(installment);
            installments.Add(installment);
        }

        return periods.Count;
    }
}
