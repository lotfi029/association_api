using BuildingBlocks.Persistence;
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
            sponsorship.Amount, firstIndex: generated, firstSeqNo: generated + 1).ValueOrThrow();

        foreach (SchedulePeriod p in periods)
        {
            SponsorshipInstallment installment = SponsorshipInstallment.Create(sponsorship.Id, p.SeqNo, p.PeriodStart, p.PeriodEnd, p.DueDate, p.ExpectedAmount).ValueOrThrow();
            db.SponsorshipInstallments.Add(installment);
            installments.Add(installment);
        }

        return periods.Count;
    }

    /// <summary>BS-A9 (owner decision D1b): how far ahead a payment may grow an open-ended schedule - at most this many
    /// periods that have not started yet.</summary>
    public const int MaxAheadToAbsorb = 60;

    /// <summary>
    /// BS-A9 (D1b, P2): a payment on an ACTIVE open-ended sponsorship that is larger than every open row generates more
    /// periods ahead to absorb it - one at a time, at the current amount, continuing the index and <c>SeqNo</c> - until the
    /// <paramref name="leftover"/> is covered, or the schedule holds <see cref="MaxAheadToAbsorb"/> periods that haven't
    /// started yet, or <see cref="Sponsorship.MaxInstallments"/> rows. What remains after that stays plain income. A
    /// suspended, cancelled or closed-ended sponsorship is never grown (the job's rule): its leftover stays income, and Resume
    /// never re-applies it (D7). Called by the payment approval under the sponsorship and installment locks it already
    /// holds (no new lock); the caller re-plans afterwards. Returns the rows added.
    /// </summary>
    public static int ExtendToAbsorb(
        FinanceDbContext db, Sponsorship sponsorship, List<SponsorshipInstallment> installments, decimal leftover, DateOnly today)
    {
        if (sponsorship.EndDate is not null || sponsorship.Status != Domain.Enums.SponsorshipStatus.Active || leftover <= 0)
        {
            return 0;
        }

        int ahead = installments.Count(i => i.PeriodStart > today);
        int added = 0;
        while (leftover > 0 && ahead < MaxAheadToAbsorb && installments.Count < Sponsorship.MaxInstallments)
        {
            int index = installments.Count;
            DateOnly start = SponsorshipScheduleBuilder.StartOf(sponsorship.StartDate, sponsorship.IntervalUnit, sponsorship.IntervalCount, index).ValueOrThrow();
            SchedulePeriod p = SponsorshipScheduleBuilder.BuildRolling(
                sponsorship.StartDate, start, sponsorship.IntervalUnit, sponsorship.IntervalCount, sponsorship.Amount, firstIndex: index, firstSeqNo: index + 1).ValueOrThrow()[0];
            SponsorshipInstallment installment = SponsorshipInstallment.Create(sponsorship.Id, p.SeqNo, p.PeriodStart, p.PeriodEnd, p.DueDate, p.ExpectedAmount).ValueOrThrow();
            db.SponsorshipInstallments.Add(installment);
            installments.Add(installment);
            leftover -= p.ExpectedAmount;
            added++;
            if (p.PeriodStart > today)
            {
                ahead++;
            }
        }

        return added;
    }
}
