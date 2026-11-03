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

    /// <summary>SPM: 1 legacy (installments), 2 monthly (plan §5).</summary>
    public SponsorshipModel Model { get; private set; } = SponsorshipModel.Legacy;

    /// <summary>SPM: the current monthly amount (Model 2; the history is <c>SponsorshipAmounts</c>).</summary>
    public decimal? MonthlyAmount { get; private set; }

    /// <summary>SPM: the first month counted (first day of the month; Model 2).</summary>
    public DateOnly? StartMonth { get; private set; }

    /// <summary>SPM: the last month counted, null = open (Model 2).</summary>
    public DateOnly? EndMonth { get; private set; }

    /// <summary>SPM: the optional «بند كفالة» (a <c>ben.NeedLines</c> id - a bare Guid, no FK).</summary>
    public Guid? NeedLineId { get; private set; }

    public bool IsMonthly => Model == SponsorshipModel.Monthly;

    /// <summary>
    /// SPM (D-6, D-7): a Monthly sponsorship, Active at once - no schedule. The legacy NOT NULL columns are filled so the
    /// installment readers never crash: Amount = the monthly amount, Month × 1, StartDate = the start month, EndDate = the
    /// last day of the end month.
    /// </summary>
    public static Result<Sponsorship> CreateMonthly(
        string number, Guid sponsorSupplierId, Guid familyId, Guid? memberId, Guid fundId, Guid categoryId, decimal monthlyAmount,
        DateOnly startMonth, DateOnly? endMonth, Guid? needLineId, string? notes, Guid createdBy, DateTime nowUtc)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (sponsorSupplierId == Guid.Empty || familyId == Guid.Empty || fundId == Guid.Empty || categoryId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (monthlyAmount <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        DateOnly start = SponsorMonthRules.MonthOf(startMonth);
        DateOnly? end = endMonth is DateOnly e ? SponsorMonthRules.MonthOf(e) : null;
        if (end is DateOnly last && last < start)
        {
            return SponsorshipErrors.MonthBeforeStart;
        }

        return new Sponsorship
        {
            Number = number,
            SponsorSupplierId = sponsorSupplierId,
            FamilyId = familyId,
            BeneficiaryId = memberId,
            FundId = fundId,
            CategoryId = categoryId,
            Amount = monthlyAmount,
            IntervalUnit = IntervalUnit.Month,
            IntervalCount = 1,
            Preset = SponsorshipPreset.Monthly,
            StartDate = start,
            EndDate = end is DateOnly l ? SponsorMonthRules.LastDay(l) : null,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            CreatedBy = createdBy,
            Status = SponsorshipStatus.Active,
            ActivatedBy = createdBy,
            ActivatedAtUtc = nowUtc,
            Model = SponsorshipModel.Monthly,
            MonthlyAmount = monthlyAmount,
            StartMonth = start,
            EndMonth = end,
            NeedLineId = needLineId,
        };
    }

    /// <summary>SPM (D-5): a new monthly amount from a month on (the caller adds the amount row). Active or Suspended.</summary>
    public Result AmendMonthly(decimal amount, DateOnly fromMonth)
    {
        if (!IsMonthly || Status is not (SponsorshipStatus.Active or SponsorshipStatus.Suspended))
        {
            return SponsorshipErrors.InvalidTransition;
        }

        if (amount <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (SponsorMonthRules.MonthOf(fromMonth) < StartMonth)
        {
            return SponsorshipErrors.MonthBeforeStart;
        }

        DateOnly last = SponsorMonthRules.MonthOf(fromMonth);
        if (EndMonth is DateOnly end && last > end)
        {
            return SponsorshipErrors.MonthBeforeStart;
        }

        MonthlyAmount = amount;
        Amount = amount;
        return Result.Success();
    }

    /// <summary>SPM (D-7): paused from a month (the caller opens the pause row).</summary>
    public Result PauseMonthly(DateOnly fromMonth, DateTime nowUtc)
    {
        if (!IsMonthly || Status != SponsorshipStatus.Active)
        {
            return SponsorshipErrors.InvalidTransition;
        }

        if (SponsorMonthRules.MonthOf(fromMonth) < StartMonth)
        {
            return SponsorshipErrors.MonthBeforeStart;
        }

        Status = SponsorshipStatus.Suspended;
        SuspendedFrom = SponsorMonthRules.MonthOf(fromMonth);
        SuspendedAtUtc = nowUtc;
        return Result.Success();
    }

    /// <summary>SPM (D-7): resumed (the caller closes the pause row before the resume month).</summary>
    public Result ResumeMonthly()
    {
        if (!IsMonthly || Status != SponsorshipStatus.Suspended)
        {
            return SponsorshipErrors.InvalidTransition;
        }

        Status = SponsorshipStatus.Active;
        SuspendedFrom = null;
        SuspendedAtUtc = null;
        return Result.Success();
    }

    /// <summary>SPM (D-7): «إنهاء» - the last counted month; status Completed.</summary>
    public Result EndMonthly(DateOnly lastMonth, string? reason, DateTime nowUtc)
    {
        if (!IsMonthly || Status is not (SponsorshipStatus.Active or SponsorshipStatus.Suspended))
        {
            return SponsorshipErrors.InvalidTransition;
        }

        Result set = SetLastMonth(lastMonth);
        if (set.IsFailure)
        {
            return set;
        }

        Status = SponsorshipStatus.Completed;
        CompleteReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        CompletedAtUtc = nowUtc;
        return Result.Success();
    }

    /// <summary>SPM (D-7): «إلغاء» - a reason and the last counted month (a month before the start = nothing counted).</summary>
    public Result CancelMonthly(string reason, DateOnly lastMonth, DateTime nowUtc)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        if (!IsMonthly || Status is SponsorshipStatus.Completed or SponsorshipStatus.Cancelled)
        {
            return SponsorshipErrors.InvalidTransition;
        }

        DateOnly last = SponsorMonthRules.MonthOf(lastMonth);
        if (last < StartMonth)
        {
            // cancelled before it ever counted: the end month is the month before the start.
            last = StartMonth!.Value.AddMonths(-1);
        }

        if (EndMonth is null || last < EndMonth)
        {
            EndMonth = last;
            EndDate = last < StartDate ? StartDate : SponsorMonthRules.LastDay(last);
        }

        Status = SponsorshipStatus.Cancelled;
        CancelReason = reason.Trim();
        CancelledAtUtc = nowUtc;
        return Result.Success();
    }

    private Result SetLastMonth(DateOnly lastMonth)
    {
        DateOnly last = SponsorMonthRules.MonthOf(lastMonth);
        if (last < StartMonth)
        {
            return SponsorshipErrors.MonthBeforeStart;
        }

        if (EndMonth is null || last < EndMonth)
        {
            EndMonth = last;
            EndDate = SponsorMonthRules.LastDay(last);
        }

        return Result.Success();
    }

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
