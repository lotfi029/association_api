using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Sponsorships;

/// <summary>SPM (plan §5): 1 = the installment model (BS-A5..A9, kept read-only after conversion); 2 = the monthly model
/// (a monthly amount from a start month, optional end month; no schedule, no allocation).</summary>
internal enum SponsorshipModel : byte
{
    Legacy = 1,
    Monthly = 2,
}

/// <summary>SPM: where a sponsor-month credit's money came from - a sponsor payment, the sponsor's balance
/// («خصم من الرصيد»), or an opening figure (reserved; the conversion writes Payment rows).</summary>
internal enum SponsorCreditSource : byte
{
    Payment = 1,
    Balance = 2,
    Opening = 3,
}

/// <summary>SPM: one month a Monthly sponsorship is paused (<see cref="ToMonth"/> null = still paused). Months are the
/// first day of the month.</summary>
internal sealed class SponsorshipPause
{
    private SponsorshipPause()
    {
    }

    public Guid Id { get; private set; }
    public Guid SponsorshipId { get; private set; }
    public DateOnly FromMonth { get; private set; }
    public DateOnly? ToMonth { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static SponsorshipPause Open(Guid sponsorshipId, DateOnly fromMonth, Guid by, DateTime nowUtc) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            SponsorshipId = sponsorshipId,
            FromMonth = SponsorMonthRules.MonthOf(fromMonth),
            CreatedBy = by,
            CreatedAtUtc = nowUtc,
        };

    /// <summary>Closes the pause before <paramref name="resumeMonth"/> (the last paused month is the month before it).</summary>
    public Result Close(DateOnly resumeMonth)
    {
        DateOnly last = SponsorMonthRules.MonthOf(resumeMonth).AddMonths(-1);
        if (last < FromMonth)
        {
            return SponsorshipErrors.MonthBeforeStart;
        }

        ToMonth = last;
        return Result.Success();
    }
}

/// <summary>SPM (DV-1): the monthly amount from a month on - one row at create, one per «تعديل المبلغ».
/// Earlier months keep their amount.</summary>
internal sealed class SponsorshipAmount
{
    private SponsorshipAmount()
    {
    }

    public Guid Id { get; private set; }
    public Guid SponsorshipId { get; private set; }
    public DateOnly FromMonth { get; private set; }
    public decimal Amount { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static SponsorshipAmount Create(Guid sponsorshipId, DateOnly fromMonth, decimal amount, Guid by, DateTime nowUtc) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            SponsorshipId = sponsorshipId,
            FromMonth = SponsorMonthRules.MonthOf(fromMonth),
            Amount = amount,
            CreatedBy = by,
            CreatedAtUtc = nowUtc,
        };

    /// <summary>A second amend for the same month replaces that month's amount.</summary>
    public void Set(decimal amount) => Amount = amount;
}

/// <summary>
/// SPM (plan §5): money a sponsor put towards one month - from a payment (<see cref="TransactionId"/> set) or from his
/// balance. Insert-only except the cancel flag («إلغاء الحساب» returns it to the balance). A Payment credit counts only while
/// its transaction is Approved with no approved reversal (D-3); a credit on a rejected or cancelled payment is void (M3).
/// </summary>
internal sealed class SponsorMonthCredit
{
    private SponsorMonthCredit()
    {
    }

    public Guid Id { get; private set; }
    public Guid SupplierId { get; private set; }
    public DateOnly Month { get; private set; }
    public decimal Amount { get; private set; }
    public SponsorCreditSource Source { get; private set; }
    public Guid? TransactionId { get; private set; }
    public Guid FundId { get; private set; }
    public bool IsCancelled { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }
    public Guid? CancelledBy { get; private set; }

    /// <summary>RVF (H2): why it was cancelled when a system step did it (a reversed payment); null for a manual cancel.</summary>
    public string? CancelReason { get; private set; }

    public Guid? CreatedBy { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static Result<SponsorMonthCredit> Create(
        Guid supplierId, DateOnly month, decimal amount, SponsorCreditSource source, Guid? transactionId, Guid fundId, Guid? by,
        DateTime nowUtc)
    {
        if (supplierId == Guid.Empty || fundId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (amount <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (source == SponsorCreditSource.Payment && transactionId is null)
        {
            return DomainErrors.IdRequired;
        }

        return new SponsorMonthCredit
        {
            Id = Guid.CreateVersion7(),
            SupplierId = supplierId,
            Month = SponsorMonthRules.MonthOf(month),
            Amount = amount,
            Source = source,
            TransactionId = transactionId,
            FundId = fundId,
            CreatedBy = by,
            CreatedAtUtc = nowUtc,
        };
    }

    public const int CancelReasonMax = 300;

    public Result Cancel(Guid by, DateTime nowUtc, string? reason = null)
    {
        if (IsCancelled)
        {
            return SponsorshipErrors.CreditCancelled;
        }

        if (reason is { Length: > CancelReasonMax })
        {
            return DomainErrors.ValueOutOfRange;
        }

        IsCancelled = true;
        CancelledBy = by;
        CancelledAtUtc = nowUtc;
        CancelReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        return Result.Success();
    }
}
