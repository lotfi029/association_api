using Finance.Domain.Enums;
using Finance.Domain.Errors;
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
    public Guid FamilyId { get; private set; }

    /// <summary>FAM-A3 (plan §2.5): the optional named family member (e.g. «كفالة يتيم: أحمد (ابن)») - a bare Guid into
    /// <c>ben.Beneficiaries</c>, no FK (the cross-module convention). Must be a member of <see cref="FamilyId"/> (the
    /// family) and Active when the sponsorship is created, edited or activated; empty = the whole family.</summary>
    public Guid? BeneficiaryId { get; private set; }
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

    public static Result<Sponsorship> Create(
        string number, Guid sponsorSupplierId, Guid beneficiaryId, Guid fundId, Guid categoryId, decimal amount,
        IntervalUnit intervalUnit, int intervalCount, SponsorshipPreset preset, DateOnly startDate, DateOnly? endDate,
        string? purpose, string? notes, Guid createdBy, Guid? memberId = null)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        Sponsorship s = new() { Number = number, CreatedBy = createdBy, Status = SponsorshipStatus.Draft };
        Result setResult2 = s.Set(sponsorSupplierId, beneficiaryId, fundId, categoryId, amount, intervalUnit, intervalCount, preset, startDate, endDate, purpose, notes);
        if (setResult2.IsFailure)
        {
            return setResult2.Error;
        }

        s.BeneficiaryId = memberId;
        return s;
    }

    public Result UpdateDraft(
        Guid sponsorSupplierId, Guid beneficiaryId, Guid fundId, Guid categoryId, decimal amount, IntervalUnit intervalUnit,
        int intervalCount, SponsorshipPreset preset, DateOnly startDate, DateOnly? endDate, string? purpose, string? notes,
        Guid? memberId = null)
    {
        Result expectResult7 = Expect(SponsorshipStatus.Draft);
        if (expectResult7.IsFailure)
        {
            return expectResult7.Error;
        }

        Result setResult = Set(sponsorSupplierId, beneficiaryId, fundId, categoryId, amount, intervalUnit, intervalCount, preset, startDate, endDate, purpose, notes);
        if (setResult.IsFailure)
        {
            return setResult.Error;
        }

        BeneficiaryId = memberId;

        return Result.Success();
    }

    private Result Set(
        Guid sponsorSupplierId, Guid beneficiaryId, Guid fundId, Guid categoryId, decimal amount, IntervalUnit intervalUnit,
        int intervalCount, SponsorshipPreset preset, DateOnly startDate, DateOnly? endDate, string? purpose, string? notes)
    {
        if (amount <= 0)
        {
            return SponsorshipErrors.InvalidTransition;
        }

        if (intervalCount is < 1 or > 366)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (endDate is DateOnly end && end < startDate)
        {
            return DomainErrors.ValueInvalid;
        }

        SponsorSupplierId = sponsorSupplierId;
        FamilyId = beneficiaryId;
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

        return Result.Success();
    }

    public Result Activate(Guid employeeId, DateTime nowUtc)
    {
        Result expectResult6 = Expect(SponsorshipStatus.Draft);
        if (expectResult6.IsFailure)
        {
            return expectResult6.Error;
        }

        Status = SponsorshipStatus.Active;
        ActivatedBy = employeeId;
        ActivatedAtUtc = nowUtc;

        return Result.Success();
    }

    /// <summary>BS-A5: Amend changes only the amount (from an effective date - the caller re-prices the unpaid, unstarted
    /// installments); the end date is never set through Amend.</summary>
    public Result Amend(decimal amount)
    {
        Result expectResult5 = Expect(SponsorshipStatus.Active);
        if (expectResult5.IsFailure)
        {
            return expectResult5.Error;
        }

        if (amount <= 0)
        {
            return SponsorshipErrors.InvalidTransition;
        }

        Amount = amount;

        return Result.Success();
    }

    /// <summary>BS-A5 (R4): a closed-ended sponsorship loses its end date and becomes open-ended - never the reverse (a stop
    /// is Complete or Cancel). The caller re-opens the periods the end date had cut and extends the schedule.</summary>
    public Result MakeOpenEnded()
    {
        Result expectResult4 = Expect(SponsorshipStatus.Active);
        if (expectResult4.IsFailure)
        {
            return expectResult4.Error;
        }

        EndDate = null;

        return Result.Success();
    }

    public Result Suspend(DateOnly from, DateTime nowUtc)
    {
        Result expectResult3 = Expect(SponsorshipStatus.Active);
        if (expectResult3.IsFailure)
        {
            return expectResult3.Error;
        }

        Status = SponsorshipStatus.Suspended;
        SuspendedFrom = from;
        SuspendedAtUtc = nowUtc;

        return Result.Success();
    }

    public Result Resume()
    {
        Result expectResult2 = Expect(SponsorshipStatus.Suspended);
        if (expectResult2.IsFailure)
        {
            return expectResult2.Error;
        }

        Status = SponsorshipStatus.Active;
        SuspendedFrom = null;
        SuspendedAtUtc = null;

        return Result.Success();
    }

    public Result Cancel(string reason, DateTime nowUtc)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        if (Status is SponsorshipStatus.Completed or SponsorshipStatus.Cancelled)
        {
            return SponsorshipErrors.InvalidTransition;
        }

        Status = SponsorshipStatus.Cancelled;
        CancelReason = reason;
        CancelledAtUtc = nowUtc;

        return Result.Success();
    }

    public Result Complete(string? reason, DateTime nowUtc)
    {
        if (Status is not (SponsorshipStatus.Active or SponsorshipStatus.Suspended))
        {
            return SponsorshipErrors.InvalidTransition;
        }

        Status = SponsorshipStatus.Completed;
        CompleteReason = reason;
        CompletedAtUtc = nowUtc;

        return Result.Success();
    }

    /// <summary>An automatically completed sponsorship (no <see cref="CompleteReason"/>) whose payment was reversed is Active
    /// again - its installments are no longer all paid.</summary>
    public Result Reopen()
    {
        Result expectResult = Expect(SponsorshipStatus.Completed);
        if (expectResult.IsFailure)
        {
            return expectResult.Error;
        }

        Status = SponsorshipStatus.Active;
        CompletedAtUtc = null;

        return Result.Success();
    }

    /// <summary>FAM-A4 (plan §4.4/§4.5): the sponsored family changed - a member moved to another family, or the family was
    /// merged. Draft, Active and Suspended only; a Completed or Cancelled sponsorship stays on the family it was paid to
    /// (history). The member, if any, is unchanged - it is the same person in another family.</summary>
    public static bool CanRetarget(SponsorshipStatus status) =>
        status is SponsorshipStatus.Draft or SponsorshipStatus.Active or SponsorshipStatus.Suspended;

    public Result Retarget(Guid beneficiaryId)
    {
        if (!CanRetarget(Status))
        {
            return SponsorshipErrors.InvalidTransition;
        }

        if (beneficiaryId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        FamilyId = beneficiaryId;

        return Result.Success();
    }

    private Result Expect(SponsorshipStatus status)
    {
        if (Status != status)
        {
            return SponsorshipErrors.InvalidTransition;
        }

        return Result.Success();
    }
}
