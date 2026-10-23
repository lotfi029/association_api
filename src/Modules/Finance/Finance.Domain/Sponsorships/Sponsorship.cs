using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Sponsorships;

/// <summary>
/// Plan §1, table 8 - «الكفالات». A sponsor (a <c>sup.Suppliers</c> donor, D-FIN-2 - a bare Guid) funds a beneficiary
/// (a bare Guid into <c>ben</c>) with <see cref="Amount"/> per period of <see cref="IntervalCount"/> ×
/// <see cref="IntervalUnit"/> (D-FIN-15), from <see cref="StartDate"/> to an optional <see cref="EndDate"/>. The schedule
/// (<see cref="SponsorshipInstallment"/> rows) is generated at <see cref="Activate"/> by the pure
/// <c>SponsorshipScheduleBuilder</c>: the whole schedule for a closed-ended sponsorship; for an open-ended one (BS-A5, no
/// <see cref="EndDate"/>) a rolling schedule up to today + 12 months, kept ahead by <c>SponsorshipScheduleExtender</c>.
/// <para>
/// Money never lives here: a payment is an Income <c>FinancialTransaction</c> with <c>SponsorshipId</c> set, allocated to
/// installments only when it is approved (D-FIN-16).
/// </para>
/// </summary>
internal sealed class Sponsorship : Entity, IAuditable
{
    /// <summary>The cap on a CLOSED-ended schedule (an open-ended one grows by the rolling window instead).</summary>
    public const int MaxInstallments = 600;

    private Sponsorship()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid SponsorSupplierId { get; private set; }
    public Guid BeneficiaryId { get; private set; }

    /// <summary>FAM-A3 (plan §2.5): the optional named family member (e.g. «كفالة يتيم: أحمد (ابن)») - a bare Guid into
    /// <c>ben.FamilyMembers</c>, no FK (the cross-module convention). Must be a member of <see cref="BeneficiaryId"/> (the
    /// family) and Active when the sponsorship is created, edited or activated; empty = the whole family.</summary>
    public Guid? MemberId { get; private set; }
    public Guid FundId { get; private set; }
    public Guid CategoryId { get; private set; }
    public decimal Amount { get; private set; }
    public IntervalUnit IntervalUnit { get; private set; }
    public int IntervalCount { get; private set; }
    public SponsorshipPreset Preset { get; private set; }
    public DateOnly StartDate { get; private set; }
    /// <summary>BS-A5 (change #4): null = open-ended - it runs until cancelled or completed by hand.</summary>
    public DateOnly? EndDate { get; private set; }

    /// <summary>BS-A5: the stored generated column <c>"EndDate" IS NULL</c>, read back by EF after each save - for queries and
    /// reads. Domain logic tests <c>EndDate is null</c> directly (this value is stale between a change and the save).</summary>
    public bool IsOpenEnded { get; private set; }
    public SponsorshipStatus Status { get; private set; }
    public string? Purpose { get; private set; }
    public string? Notes { get; private set; }
    public Guid CreatedBy { get; private set; }
    public Guid? ActivatedBy { get; private set; }
    public DateTime? ActivatedAtUtc { get; private set; }

    /// <summary>The date a suspension takes effect from (installments due on or after it are suspended).</summary>
    public DateOnly? SuspendedFrom { get; private set; }

    public DateTime? SuspendedAtUtc { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }
    public string? CancelReason { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public string? CompleteReason { get; private set; }

    public static Sponsorship Create(
        string number, Guid sponsorSupplierId, Guid beneficiaryId, Guid fundId, Guid categoryId, decimal amount,
        IntervalUnit intervalUnit, int intervalCount, SponsorshipPreset preset, DateOnly startDate, DateOnly? endDate,
        string? purpose, string? notes, Guid createdBy, Guid? memberId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        Sponsorship s = new() { Number = number, CreatedBy = createdBy, Status = SponsorshipStatus.Draft };
        s.Set(sponsorSupplierId, beneficiaryId, fundId, categoryId, amount, intervalUnit, intervalCount, preset, startDate, endDate, purpose, notes);
        s.MemberId = memberId;
        return s;
    }

    public void UpdateDraft(
        Guid sponsorSupplierId, Guid beneficiaryId, Guid fundId, Guid categoryId, decimal amount, IntervalUnit intervalUnit,
        int intervalCount, SponsorshipPreset preset, DateOnly startDate, DateOnly? endDate, string? purpose, string? notes,
        Guid? memberId = null)
    {
        Expect(SponsorshipStatus.Draft);
        Set(sponsorSupplierId, beneficiaryId, fundId, categoryId, amount, intervalUnit, intervalCount, preset, startDate, endDate, purpose, notes);
        MemberId = memberId;
    }

    private void Set(
        Guid sponsorSupplierId, Guid beneficiaryId, Guid fundId, Guid categoryId, decimal amount, IntervalUnit intervalUnit,
        int intervalCount, SponsorshipPreset preset, DateOnly startDate, DateOnly? endDate, string? purpose, string? notes)
    {
        if (amount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "A sponsorship amount is positive.");
        }

        if (intervalCount is < 1 or > 366)
        {
            throw new ArgumentOutOfRangeException(nameof(intervalCount), "The interval count is between 1 and 366.");
        }

        if (endDate is DateOnly end && end < startDate)
        {
            throw new ArgumentException("The end date is on or after the start date.", nameof(endDate));
        }

        SponsorSupplierId = sponsorSupplierId;
        BeneficiaryId = beneficiaryId;
        FundId = fundId;
        CategoryId = categoryId;
        Amount = amount;
        IntervalUnit = intervalUnit;
        IntervalCount = intervalCount;
        Preset = preset;
        StartDate = startDate;
        EndDate = endDate;
        Purpose = purpose;
        Notes = notes;
    }

    public void Activate(Guid employeeId, DateTime nowUtc)
    {
        Expect(SponsorshipStatus.Draft);
        Status = SponsorshipStatus.Active;
        ActivatedBy = employeeId;
        ActivatedAtUtc = nowUtc;
    }

    /// <summary>BS-A5: Amend changes only the amount (from an effective date - the caller re-prices the unpaid, unstarted
    /// installments); the end date is never set through Amend.</summary>
    public void Amend(decimal amount)
    {
        Expect(SponsorshipStatus.Active);
        if (amount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "A sponsorship amount is positive.");
        }

        Amount = amount;
    }

    /// <summary>BS-A5 (R4): a closed-ended sponsorship loses its end date and becomes open-ended - never the reverse (a stop
    /// is Complete or Cancel). The caller re-opens the periods the end date had cut and extends the schedule.</summary>
    public void MakeOpenEnded()
    {
        Expect(SponsorshipStatus.Active);
        EndDate = null;
    }

    public void Suspend(DateOnly from, DateTime nowUtc)
    {
        Expect(SponsorshipStatus.Active);
        Status = SponsorshipStatus.Suspended;
        SuspendedFrom = from;
        SuspendedAtUtc = nowUtc;
    }

    public void Resume()
    {
        Expect(SponsorshipStatus.Suspended);
        Status = SponsorshipStatus.Active;
        SuspendedFrom = null;
        SuspendedAtUtc = null;
    }

    public void Cancel(string reason, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (Status is SponsorshipStatus.Completed or SponsorshipStatus.Cancelled)
        {
            throw new InvalidOperationException("A completed or cancelled sponsorship cannot be cancelled.");
        }

        Status = SponsorshipStatus.Cancelled;
        CancelReason = reason;
        CancelledAtUtc = nowUtc;
    }

    public void Complete(string? reason, DateTime nowUtc)
    {
        if (Status is not (SponsorshipStatus.Active or SponsorshipStatus.Suspended))
        {
            throw new InvalidOperationException("Only an active or suspended sponsorship can be completed.");
        }

        Status = SponsorshipStatus.Completed;
        CompleteReason = reason;
        CompletedAtUtc = nowUtc;
    }

    /// <summary>An automatically completed sponsorship (no <see cref="CompleteReason"/>) whose payment was reversed is Active
    /// again - its installments are no longer all paid.</summary>
    public void Reopen()
    {
        Expect(SponsorshipStatus.Completed);
        Status = SponsorshipStatus.Active;
        CompletedAtUtc = null;
    }

    /// <summary>FAM-A4 (plan §4.4/§4.5): the sponsored family changed - a member moved to another family, or the family was
    /// merged. Draft, Active and Suspended only; a Completed or Cancelled sponsorship stays on the family it was paid to
    /// (history). The member, if any, is unchanged - it is the same person in another family.</summary>
    public static bool CanRetarget(SponsorshipStatus status) =>
        status is SponsorshipStatus.Draft or SponsorshipStatus.Active or SponsorshipStatus.Suspended;

    public void Retarget(Guid beneficiaryId)
    {
        if (!CanRetarget(Status))
        {
            throw new InvalidOperationException($"A {Status} sponsorship is not retargeted.");
        }

        if (beneficiaryId == Guid.Empty)
        {
            throw new ArgumentException("A beneficiary is required.", nameof(beneficiaryId));
        }

        BeneficiaryId = beneficiaryId;
    }

    private void Expect(SponsorshipStatus status)
    {
        if (Status != status)
        {
            throw new InvalidOperationException($"Expected status {status}, found {Status}.");
        }
    }
}
