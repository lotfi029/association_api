using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Sponsorships;

/// <summary>
/// Plan §1, table 9 - «جدول الاستحقاقات». One period of a <see cref="Sponsorship"/>: due on <see cref="DueDate"/> (the
/// period start), expecting <see cref="ExpectedAmount"/>. <see cref="PaidAmount"/> is always the sum of the non-reversed
/// <see cref="SponsorshipAllocation"/> rows that point at it (checked by <c>scripts/kproof/sql/fin_sponsorship_check.sql</c>);
/// <c>CHECK (PaidAmount BETWEEN 0 AND ExpectedAmount)</c>. Paid, PartiallyPaid and Overdue are derived on read, never
/// stored (F0 disagreement 6).
/// </summary>
internal sealed class SponsorshipInstallment : Entity, IAuditable
{
    private SponsorshipInstallment()
    {
    }

    public Guid SponsorshipId { get; private set; }
    public int SeqNo { get; private set; }
    public DateOnly PeriodStart { get; private set; }
    public DateOnly PeriodEnd { get; private set; }
    public DateOnly DueDate { get; private set; }
    public decimal ExpectedAmount { get; private set; }
    public decimal PaidAmount { get; private set; }
    public InstallmentState State { get; private set; }

    public decimal Remaining => ExpectedAmount - PaidAmount;

    public static SponsorshipInstallment Create(
        Guid sponsorshipId, int seqNo, DateOnly periodStart, DateOnly periodEnd, DateOnly dueDate, decimal expectedAmount)
    {
        if (expectedAmount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(expectedAmount), "An installment expects a positive amount.");
        }

        return new SponsorshipInstallment
        {
            SponsorshipId = sponsorshipId,
            SeqNo = seqNo,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            DueDate = dueDate,
            ExpectedAmount = expectedAmount,
            State = InstallmentState.Open,
        };
    }

    /// <summary>Amend: a new expected amount on an unpaid installment only.</summary>
    public void SetExpected(decimal expectedAmount)
    {
        if (expectedAmount <= 0 || expectedAmount < PaidAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(expectedAmount), "The expected amount is positive and not below what is paid.");
        }

        ExpectedAmount = expectedAmount;
    }

    /// <summary>Recomputed from the allocations by the caller (FIFO allocation, reversal, credit application).</summary>
    public void SetPaid(decimal paidAmount)
    {
        if (paidAmount < 0 || paidAmount > ExpectedAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(paidAmount), "The paid amount is between 0 and the expected amount.");
        }

        PaidAmount = paidAmount;
    }

    /// <summary>Amend: the period's end follows the sponsorship's (possibly moved) end date.</summary>
    public void SetPeriodEnd(DateOnly periodEnd)
    {
        if (periodEnd < PeriodStart)
        {
            throw new ArgumentOutOfRangeException(nameof(periodEnd), "A period ends on or after its start.");
        }

        PeriodEnd = periodEnd;
    }

    public void Suspend() => State = InstallmentState.Suspended;

    public void Reopen() => State = InstallmentState.Open;

    public void Cancel() => State = InstallmentState.Cancelled;

    public void Waive() => State = InstallmentState.Waived;
}
