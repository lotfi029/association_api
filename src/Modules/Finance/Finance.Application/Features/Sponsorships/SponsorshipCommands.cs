using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Application.Features.Lookups;
using Finance.Application.Features.Programs;
using Finance.Application.Features.SponsorMonth;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Domain.Sponsorships;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Sponsorships;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Sponsorships;

/// <summary>The shared input rules of a sponsorship (D-FIN-15): a positive amount (2 decimals, ≤ 100,000,000), a known
/// preset, and for Custom a unit and a count between 1 and 366; the end date on or after the start date.</summary>
internal static class SponsorshipInput
{
    public static bool PresetIsValid(string? preset) => EnumInput.TryParseDefined(preset, out SponsorshipPreset _);

    /// <summary>BS-A5: a schedule bigger than <see cref="Sponsorship.MaxInstallments"/> is refused - a closed-ended one in
    /// full, an open-ended one up to its first rolling horizon (an open-ended sponsorship that starts far in the past would
    /// otherwise generate every period since).</summary>
    public static bool TooLarge(DateOnly start, DateOnly? end, IntervalUnit unit, int count, decimal amount, DateOnly today) =>
        (end is DateOnly e
            ? CountOf(SponsorshipScheduleBuilder.Build(start, e, unit, count, amount))
            : CountOf(SponsorshipScheduleBuilder.BuildRolling(start, SponsorshipScheduleBuilder.RollingHorizon(today), unit, count, amount, 0, 1)))
        > Sponsorship.MaxInstallments;

    /// <summary>An invalid interval (refused by its own rule) counts as no rows here, not as too many.</summary>
    private static int CountOf(Result<IReadOnlyList<SchedulePeriod>> periods) => periods.IsSuccess ? periods.Value!.Count : 0;

    public static (IntervalUnit Unit, int Count) Interval(string preset, string? unit, int? count)
    {
        SponsorshipPreset p = EnumInput.TryParseDefined(preset, out SponsorshipPreset parsed) ? parsed : SponsorshipPreset.Monthly;
        IntervalUnit u = unit is not null && EnumInput.TryParseDefined(unit, out IntervalUnit pu) ? pu : IntervalUnit.Month;
        return SponsorshipScheduleBuilder.Interval(p, u, count ?? 1);
    }

    public static void Rules<T>(
        AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, decimal>> amount, System.Linq.Expressions.Expression<Func<T, string>> preset,
        Func<T, string> presetOf, Func<T, string?> unitOf, Func<T, int?> countOf, Func<T, DateOnly> startOf, Func<T, DateOnly?> endOf,
        System.Linq.Expressions.Expression<Func<T, string?>> purpose, System.Linq.Expressions.Expression<Func<T, string?>> notes)
    {
        v.RuleFor(amount).GreaterThan(0).WithMessage("مبلغ الكفالة يجب أن يكون أكبر من صفر.");
        v.RuleFor(amount).LessThanOrEqualTo(100_000_000m).WithMessage("مبلغ الكفالة لا يتجاوز 100,000,000.");
        v.RuleFor(amount).PrecisionScale(18, 2, true).WithMessage("مبلغ الكفالة لا يتجاوز منزلتين عشريتين.");
        v.RuleFor(preset).Must(PresetIsValid).WithMessage("نوع الدورة يجب أن يكون Weekly أو Monthly أو Quarterly أو SemiAnnual أو Yearly أو Custom.");
        v.RuleFor(x => x).Must(x => presetOf(x) != nameof(SponsorshipPreset.Custom)
                || unitOf(x) is not null && EnumInput.TryParseDefined(unitOf(x), out IntervalUnit _) && countOf(x) is >= 1 and <= 366)
            .WithMessage("الدورة المخصصة تحتاج وحدة (Day/Week/Month/Year) وعددًا بين 1 و366.");
        // BS-A5 (change #4): the end date is optional (none = open-ended); when given it is on or after the start.
        v.RuleFor(x => x).Must(x => endOf(x) is not DateOnly end || end >= startOf(x)).WithMessage("تاريخ النهاية يجب أن يكون في تاريخ البداية أو بعده.");
        v.RuleFor(purpose).MaximumLength(500);
        v.RuleFor(notes).MaximumLength(1000);
    }
}

/// <summary>The party checks and the fund/category defaults, in one place (plan §2 "Sponsorship create").</summary>
internal static class SponsorshipChecks
{
    /// <summary>D-FIN-2: the sponsor is a supplier row that exists, is active and is not a Vendor (409
    /// <c>Sponsorship.SponsorNotDonor</c>); the beneficiary exists and is active (409 <c>Sponsorship.BeneficiaryInactive</c>).</summary>
    /// <remarks>BS-A4: the beneficiary goes through <see cref="FamilyLinkGuard"/> on <paramref name="db"/> (the shared
    /// lock a beneficiary delete waits for).</remarks>
    /// <remarks>FAM-A3: <paramref name="memberId"/>, when given, goes through <see cref="BeneficiaryLinkGuard"/>: a member of
    /// the family (409 <c>Sponsorship.MemberNotInFamily</c>) and Active (409 <c>Sponsorship.MemberInactive</c>).</remarks>
    public static async Task<Result> PartiesAsync(
        FinanceDbContext db, ISupplierDirectory suppliers, IFamilyDirectory beneficiaries, Guid sponsorId, Guid beneficiaryId,
        Guid? memberId, CancellationToken ct)
    {
        SupplierRef? sponsor = (await suppliers.GetAsync([sponsorId], ct)).FirstOrDefault();
        if (sponsor is null)
        {
            return Result.Failure(TransactionErrors.SupplierNotFound);
        }

        if (sponsor.SupplierType == "Vendor")
        {
            return Result.Failure(SponsorshipErrors.SponsorNotDonor);
        }

        if (!sponsor.IsActive)
        {
            return Result.Failure(SponsorshipErrors.SponsorInactive);
        }

        Result family = await FamilyLinkGuard.CheckAsync(db, beneficiaries, beneficiaryId, ct) switch
        {
            FamilyLinkState.NotFound => Result.Failure(TransactionErrors.BeneficiaryNotFound),
            FamilyLinkState.Inactive => Result.Failure(SponsorshipErrors.BeneficiaryInactive),
            _ => Result.Success(),
        };
        if (family.IsFailure || memberId is not Guid member)
        {
            return family;
        }

        return await BeneficiaryLinkGuard.CheckAsync(db, beneficiaries, member, beneficiaryId, ct) switch
        {
            BeneficiaryLinkState.NotInFamily => Result.Failure(SponsorshipErrors.MemberNotInFamily),
            BeneficiaryLinkState.Inactive => Result.Failure(SponsorshipErrors.MemberInactive),
            _ => Result.Success(),
        };
    }

    /// <summary>The fund (default: General) in scope and active, and the income category (default: «كفالات») that fits it.</summary>
    public static async Task<Result<(Guid FundId, Guid CategoryId)>> FundAndCategoryAsync(
        FinanceDbContext db, IFundContext fundContext, Guid? fundId, Guid? categoryId, CancellationToken ct)
    {
        Guid resolvedFund = fundId ?? await db.Funds.Where(f => f.Kind == FundKind.General).Select(f => f.Id).FirstAsync(ct);
        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, resolvedFund, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<(Guid, Guid)>(scope.Error);
        }

        Fund fund = await db.Funds.AsNoTracking().FirstAsync(f => f.Id == resolvedFund, ct);
        if (!fund.IsActive)
        {
            return Result.Failure<(Guid, Guid)>(FinanceErrors.FundInactive);
        }

        TransactionCategory? category = categoryId is Guid c
            ? await db.TransactionCategories.AsNoTracking().FirstOrDefaultAsync(x => x.Id == c, ct)
            : await db.TransactionCategories.AsNoTracking().FirstOrDefaultAsync(x => x.Code == TransactionCategory.SystemCodes.Sponsorships, ct);
        if (category is null)
        {
            return Result.Failure<(Guid, Guid)>(FinanceErrors.CategoryNotFound);
        }

        if (!category.IsActive || category.Direction != CategoryDirection.Income || !CategoryRules.Fits(category.AppliesTo, fund.Kind))
        {
            return Result.Failure<(Guid, Guid)>(TransactionErrors.CategoryMismatch);
        }

        return Result.Success((resolvedFund, category.Id));
    }
}

internal sealed class CreateSponsorshipValidator : AbstractValidator<CreateSponsorshipCommand>
{
    public CreateSponsorshipValidator()
    {
        RuleFor(c => c.SponsorSupplierId).NotEmpty();
        RuleFor(c => c.FamilyId).NotEmpty();
        SponsorshipInput.Rules(this, c => c.Amount, c => c.Preset, c => c.Preset, c => c.IntervalUnit, c => c.IntervalCount,
            c => c.StartDate, c => c.EndDate, c => c.Purpose, c => c.Notes);
    }
}

/// <summary>Finance.Sponsorships.Manage. A Draft sponsorship (<c>SPN_</c>). The schedule is generated at activation; a
/// closed-ended one's size is checked now (≤ 600 installments, 400 otherwise). BS-A5: no end date = open-ended.</summary>
internal sealed class CreateSponsorshipHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers, IFamilyDirectory beneficiaries,
    TimeProvider timeProvider)
    : ICommandHandler<CreateSponsorshipCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateSponsorshipCommand command, CancellationToken ct = default)
    {
        Result parties = await SponsorshipChecks.PartiesAsync(db, suppliers, beneficiaries, command.SponsorSupplierId, command.FamilyId, command.BeneficiaryId, ct);
        if (parties.IsFailure)
        {
            return Result.Failure<Guid>(parties.Error);
        }

        Result<(Guid FundId, Guid CategoryId)> fc = await SponsorshipChecks.FundAndCategoryAsync(db, fundContext, command.FundId, command.CategoryId, ct);
        if (fc.IsFailure)
        {
            return Result.Failure<Guid>(fc.Error);
        }

        (IntervalUnit unit, int count) = SponsorshipInput.Interval(command.Preset, command.IntervalUnit, command.IntervalCount);
        if (SponsorshipInput.TooLarge(command.StartDate, command.EndDate, unit, count, command.Amount, OrganizationCalendar.Today(timeProvider)))
        {
            return Result.Failure<Guid>(SponsorshipErrors.TooManyInstallments);
        }

        // The new sponsorship's fund, named here as the gate every money write names (AMS0002 checks per method).
        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fc.Value.FundId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        string number = await DocumentNumbering.NextAsync(db, "spn", "SPN", ct);
        Result<Sponsorship> sponsorshipResult = Sponsorship.Create(
            number, command.SponsorSupplierId, command.FamilyId, fc.Value.FundId, fc.Value.CategoryId, command.Amount, unit, count,
            EnumInput.TryParseDefined(command.Preset, out SponsorshipPreset p) ? p : SponsorshipPreset.Custom,
            command.StartDate, command.EndDate, command.Purpose, command.Notes, Guid.Parse(currentUser.UserId!), command.BeneficiaryId).AddTo(db.Sponsorships);
        if (sponsorshipResult.IsFailure)
        {
            return sponsorshipResult.Error;
        }

        Sponsorship sponsorship = sponsorshipResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(sponsorship.Id);
    }
}

internal sealed class UpdateSponsorshipValidator : AbstractValidator<UpdateSponsorshipCommand>
{
    public UpdateSponsorshipValidator()
    {
        RuleFor(c => c.SponsorSupplierId).NotEmpty();
        RuleFor(c => c.FamilyId).NotEmpty();
        SponsorshipInput.Rules(this, c => c.Amount, c => c.Preset, c => c.Preset, c => c.IntervalUnit, c => c.IntervalCount,
            c => c.StartDate, c => c.EndDate, c => c.Purpose, c => c.Notes);
    }
}

/// <summary>Finance.Sponsorships.Manage. A Draft is editable (409 <c>Sponsorship.InvalidTransition</c> otherwise), with the
/// same checks as create.</summary>
internal sealed class UpdateSponsorshipHandler(
    FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IFamilyDirectory beneficiaries, TimeProvider timeProvider)
    : ICommandHandler<UpdateSponsorshipCommand>
{
    public async Task<Result> HandleAsync(UpdateSponsorshipCommand command, CancellationToken ct = default)
    {
        Sponsorship? s = await db.Sponsorships.ApplyFundScope(fundContext).FirstOrDefaultAsync(x => x.Id == command.Id, ct);
        if (s is null)
        {
            return Result.Failure(SponsorshipErrors.NotFound);
        }

        if (s.Status != SponsorshipStatus.Draft)
        {
            return Result.Failure(SponsorshipErrors.InvalidTransition);
        }

        if (s.IsMonthly)
        {
            return Result.Failure(SponsorshipErrors.ModelMonthly);
        }

        Result parties = await SponsorshipChecks.PartiesAsync(db, suppliers, beneficiaries, command.SponsorSupplierId, command.FamilyId, command.BeneficiaryId, ct);
        if (parties.IsFailure)
        {
            return parties;
        }

        Result<(Guid FundId, Guid CategoryId)> fc = await SponsorshipChecks.FundAndCategoryAsync(db, fundContext, command.FundId, command.CategoryId, ct);
        if (fc.IsFailure)
        {
            return fc;
        }

        (IntervalUnit unit, int count) = SponsorshipInput.Interval(command.Preset, command.IntervalUnit, command.IntervalCount);
        if (SponsorshipInput.TooLarge(command.StartDate, command.EndDate, unit, count, command.Amount, OrganizationCalendar.Today(timeProvider)))
        {
            return Result.Failure(SponsorshipErrors.TooManyInstallments);
        }

        Result updateDraftResult = s.UpdateDraft(command.SponsorSupplierId, command.FamilyId, fc.Value.FundId, fc.Value.CategoryId, command.Amount, unit, count,
            EnumInput.TryParseDefined(command.Preset, out SponsorshipPreset p) ? p : SponsorshipPreset.Custom,
            command.StartDate, command.EndDate, command.Purpose, command.Notes, command.BeneficiaryId);
        if (updateDraftResult.IsFailure)
        {
            return updateDraftResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Sponsorships.Manage. Draft → Active: the sponsor and the beneficiary are checked again (both must still be
/// active), and the schedule is generated - the whole one for a closed-ended sponsorship (<see cref="SponsorshipScheduleBuilder"/>),
/// the rolling 12 months ahead for an open-ended one (<see cref="SponsorshipScheduleExtender"/>, BS-A5).</summary>
internal sealed class ActivateSponsorshipHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider, ISupplierDirectory suppliers,
    IFamilyDirectory beneficiaries) : ICommandHandler<ActivateSponsorshipCommand>
{
    public async Task<Result> HandleAsync(ActivateSponsorshipCommand command, CancellationToken ct = default)
    {
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"Sponsorships\" WHERE \"Id\" = {command.Id} FOR UPDATE").ToListAsync(ct);
        Sponsorship? s = await db.Sponsorships.ApplyFundScope(fundContext).FirstOrDefaultAsync(x => x.Id == command.Id, ct);
        if (s is null)
        {
            return Result.Failure(SponsorshipErrors.NotFound);
        }

        if (s.Status != SponsorshipStatus.Draft)
        {
            return Result.Failure(SponsorshipErrors.InvalidTransition);
        }

        // RVF: the parties are checked for both models - a Monthly draft used to skip them.
        Result parties = await SponsorshipChecks.PartiesAsync(db, suppliers, beneficiaries, s.SponsorSupplierId, s.FamilyId, s.BeneficiaryId, ct);
        if (parties.IsFailure)
        {
            return parties;
        }

        if (s.IsMonthly)
        {
            // SPM (M4): a converted Monthly draft is activated with no schedule.
            Result activated = s.Activate(Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
            if (activated.IsFailure)
            {
                return activated;
            }

            await db.SaveChangesAsync(ct);
            await ProgramLinks.SyncAsync(db, s, OrganizationCalendar.Today(timeProvider), Guid.Parse(currentUser.UserId!), timeProvider, ct);
            return Result.Success();
        }

        if (s.EndDate is DateOnly end)
        {
            Result<IReadOnlyList<SchedulePeriod>> built = SponsorshipScheduleBuilder.Build(s.StartDate, end, s.IntervalUnit, s.IntervalCount, s.Amount);
            if (built.IsFailure)
            {
                return built.Error;
            }

            IReadOnlyList<SchedulePeriod> periods = built.Value!;
            if (periods.Count > Sponsorship.MaxInstallments)
            {
                return Result.Failure(SponsorshipErrors.TooManyInstallments);
            }

            foreach (SchedulePeriod p in periods)
            {
                Result<SponsorshipInstallment> sponsorshipInstallment1 = SponsorshipInstallment.Create(s.Id, p.SeqNo, p.PeriodStart, p.PeriodEnd, p.DueDate, p.ExpectedAmount).AddTo(db.SponsorshipInstallments);
                if (sponsorshipInstallment1.IsFailure)
                {
                    return sponsorshipInstallment1.Error;
                }

            }
        }
        else
        {
            DateOnly today = OrganizationCalendar.Today(timeProvider);
            if (SponsorshipInput.TooLarge(s.StartDate, null, s.IntervalUnit, s.IntervalCount, s.Amount, today))
            {
                return Result.Failure(SponsorshipErrors.TooManyInstallments);
            }

            SponsorshipScheduleExtender.Extend(db, s, [], today);
        }

        Result activateResult = s.Activate(Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
        if (activateResult.IsFailure)
        {
            return activateResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class AmendSponsorshipValidator : AbstractValidator<AmendSponsorshipCommand>
{
    public AmendSponsorshipValidator()
    {
        RuleFor(c => c.Amount).GreaterThan(0).WithMessage("مبلغ الكفالة يجب أن يكون أكبر من صفر.");
        RuleFor(c => c.Amount).LessThanOrEqualTo(100_000_000m).WithMessage("مبلغ الكفالة لا يتجاوز 100,000,000.");
        RuleFor(c => c.Amount).PrecisionScale(18, 2, true).WithMessage("مبلغ الكفالة لا يتجاوز منزلتين عشريتين.");
    }
}

/// <summary>
/// Finance.Sponsorships.Manage (plan §2 Amend; BS-A5 + R4). Active only. A new amount from the effective date: every unpaid,
/// unstarted Open installment (<c>PaidAmount = 0</c>, <c>PeriodStart ≥ effectiveDate</c>) expects it; paid ones never change.
/// The end date is not set through Amend any more (BS-A5: "amend only changes the amount"); <c>MakeOpenEnded</c> (R4) turns
/// a closed-ended sponsorship into an open-ended one - its end date goes, periods the end date had cut are open again, and
/// the rolling schedule is extended. Never the reverse: a stop is Complete or Cancel. An open-ended sponsorship's rolling
/// schedule is extended in the same transaction (R2), so the new amount reaches the rows it generates. Locks: the
/// sponsorship row, then its installments (S2).
/// </summary>
internal sealed class AmendSponsorshipHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ICurrentUser currentUser) : ICommandHandler<AmendSponsorshipCommand>
{
    public async Task<Result> HandleAsync(AmendSponsorshipCommand command, CancellationToken ct = default)
    {
        SponsorshipState? state = await SponsorshipLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure(SponsorshipErrors.NotFound);
        }

        if (state.Sponsorship.IsMonthly)
        {
            // SPM (M4): a Monthly sponsorship never runs the installment logic.
            Result monthly = await MonthlyLifecycle.AmendAsync(db, state.Sponsorship, command.Amount, command.EffectiveDate, MonthlyUser.Id(currentUser), timeProvider, ct);
            if (monthly.IsSuccess)
            {
                await ProgramLinks.SyncAsync(db, state.Sponsorship, OrganizationCalendar.Today(timeProvider), MonthlyUser.Id(currentUser), timeProvider, ct);
            }

            return monthly;
        }

        Sponsorship s = state.Sponsorship;
        if (s.Status != SponsorshipStatus.Active)
        {
            return Result.Failure(SponsorshipErrors.InvalidTransition);
        }

        if (command.EffectiveDate < s.StartDate || s.EndDate is DateOnly end && command.EffectiveDate > end)
        {
            return Result.Failure(SponsorshipErrors.EffectiveDateInvalid);
        }

        if (command.MakeOpenEnded == true && s.EndDate is not null)
        {
            Result makeOpenEndedResult = s.MakeOpenEnded();
            if (makeOpenEndedResult.IsFailure)
            {
                return makeOpenEndedResult.Error;
            }

            foreach (SponsorshipInstallment i in state.Installments)
            {
                // A period an earlier shortening cancelled is open again, and the last one is no longer clamped to the old
                // end date - every period ends the day before the next starts.
                if (i.State == InstallmentState.Cancelled)
                {
                    i.Reopen();

                }

                Result setPeriodEndResult = i.SetPeriodEnd(SponsorshipScheduleBuilder.StartOf(s.StartDate, s.IntervalUnit, s.IntervalCount, i.SeqNo).Value.AddDays(-1));
                if (setPeriodEndResult.IsFailure)
                {
                    return setPeriodEndResult.Error;
                }

            }
        }

        foreach (SponsorshipInstallment i in state.Installments.Where(i => i.State == InstallmentState.Open && i.PaidAmount == 0 && i.PeriodStart >= command.EffectiveDate))
        {
            Result setExpectedResult = i.SetExpected(command.Amount);
            if (setExpectedResult.IsFailure)
            {
                return setExpectedResult.Error;
            }

        }

        Result amendResult = s.Amend(command.Amount);
        if (amendResult.IsFailure)
        {
            return amendResult.Error;
        }

        SponsorshipScheduleExtender.Extend(db, s, state.Installments, OrganizationCalendar.Today(timeProvider));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Sponsorships.Manage. Active → Suspended from a date: every open installment due on or after it that is
/// not fully paid - partly paid included (FIN-FIX-1 C1) - is Suspended, keeping what it received (not expected, not
/// overdue - O6). The rule is <see cref="SponsorshipLedger.ParkUnpaid"/>.</summary>
internal sealed class SuspendSponsorshipHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ICurrentUser currentUser) : ICommandHandler<SuspendSponsorshipCommand>
{
    public async Task<Result> HandleAsync(SuspendSponsorshipCommand command, CancellationToken ct = default)
    {
        SponsorshipState? state = await SponsorshipLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure(SponsorshipErrors.NotFound);
        }

        if (state.Sponsorship.IsMonthly)
        {
            // SPM (M4): a Monthly sponsorship never runs the installment logic.
            Result monthly = await MonthlyLifecycle.PauseAsync(db, state.Sponsorship, command.FromDate, MonthlyUser.Id(currentUser), timeProvider, ct);
            if (monthly.IsSuccess)
            {
                await ProgramLinks.SyncAsync(db, state.Sponsorship, OrganizationCalendar.Today(timeProvider), MonthlyUser.Id(currentUser), timeProvider, ct);
            }

            return monthly;
        }

        if (state.Sponsorship.Status != SponsorshipStatus.Active)
        {
            return Result.Failure(SponsorshipErrors.InvalidTransition);
        }

        Result suspendResult = state.Sponsorship.Suspend(command.FromDate, timeProvider.GetUtcNow().UtcDateTime);
        if (suspendResult.IsFailure)
        {
            return suspendResult.Error;
        }

        SponsorshipLedger.ParkUnpaid(state);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Sponsorships.Manage. Suspended → Active: the suspended installments are Open again, and an open-ended
/// sponsorship's rolling schedule is extended in the same transaction (BS-A5, R2 - the job skips a suspended one, so a long
/// suspension leaves it behind). No credit is applied any more (BS-A5).</summary>
internal sealed class ResumeSponsorshipHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider) : ICommandHandler<ResumeSponsorshipCommand>
{
    public async Task<Result> HandleAsync(ResumeSponsorshipCommand command, CancellationToken ct = default)
    {
        SponsorshipState? state = await SponsorshipLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure(SponsorshipErrors.NotFound);
        }

        if (state.Sponsorship.IsMonthly)
        {
            // SPM (M4): a Monthly sponsorship never runs the installment logic.
            Result monthly = await MonthlyLifecycle.ResumeAsync(db, state.Sponsorship, command.Month ?? MonthlyLifecycle.Today(timeProvider), ct);
            if (monthly.IsSuccess)
            {
                await ProgramLinks.SyncAsync(db, state.Sponsorship, OrganizationCalendar.Today(timeProvider), null, timeProvider, ct);
            }

            return monthly;
        }

        if (state.Sponsorship.Status != SponsorshipStatus.Suspended)
        {
            return Result.Failure(SponsorshipErrors.InvalidTransition);
        }

        foreach (SponsorshipInstallment i in state.Installments.Where(i => i.State == InstallmentState.Suspended))
        {
            i.Reopen();

        }

        Result resumeResult = state.Sponsorship.Resume();
        if (resumeResult.IsFailure)
        {
            return resumeResult.Error;
        }

        SponsorshipScheduleExtender.Extend(db, state.Sponsorship, state.Installments, OrganizationCalendar.Today(timeProvider));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CancelSponsorshipValidator : AbstractValidator<CancelSponsorshipCommand>
{
    public CancelSponsorshipValidator()
    {
        RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الإلغاء مطلوب.").MaximumLength(500);
        // RVF: a month outside 2000-2100 is a typing mistake, never a real last month.
        RuleFor(c => c.LastMonth).Must(m => m is null || m.Value.Year is >= 2000 and <= 2100).WithMessage("أدخل شهرًا صحيحًا.");
    }
}

/// <summary>Finance.Sponsorships.Manage. → Cancelled, with a reason: every future installment not fully paid - partly paid
/// included (FIN-FIX-1 C1) - is Cancelled, keeping what it received (<see cref="SponsorshipLedger.ParkUnpaid"/>); refused
/// while a payment is PendingApproval (409 <c>Sponsorship.HasPendingPayments</c>). Credit left over stays on the sponsorship
/// («رصيد دائن»); there is no refund path in v1 (R7 default).</summary>
internal sealed class CancelSponsorshipHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider) : ICommandHandler<CancelSponsorshipCommand>
{
    public async Task<Result> HandleAsync(CancelSponsorshipCommand command, CancellationToken ct = default)
    {
        SponsorshipState? state = await SponsorshipLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure(SponsorshipErrors.NotFound);
        }

        if (state.Sponsorship.IsMonthly)
        {
            // SPM (M4): a Monthly sponsorship never runs the installment logic.
            Result monthly = await MonthlyLifecycle.CancelAsync(db, state.Sponsorship, command.Reason, command.LastMonth ?? MonthlyLifecycle.Today(timeProvider), MonthlyUser.Id(currentUser), timeProvider, ct);
            if (monthly.IsSuccess)
            {
                await ProgramLinks.SyncAsync(db, state.Sponsorship, OrganizationCalendar.Today(timeProvider), MonthlyUser.Id(currentUser), timeProvider, ct);
            }

            return monthly;
        }

        if (state.Sponsorship.Status is SponsorshipStatus.Completed or SponsorshipStatus.Cancelled)
        {
            return Result.Failure(SponsorshipErrors.InvalidTransition);
        }

        if (await SponsorshipQueries.HasPendingPaymentAsync(db, fundContext, state.Sponsorship.Id, ct))
        {
            return Result.Failure(SponsorshipErrors.HasPendingPayments);
        }

        Result cancelResult = state.Sponsorship.Cancel(command.Reason.Trim(), timeProvider.GetUtcNow().UtcDateTime);
        if (cancelResult.IsFailure)
        {
            return cancelResult.Error;
        }

        SponsorshipLedger.ParkUnpaid(state);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CompleteSponsorshipValidator : AbstractValidator<CompleteSponsorshipCommand>
{
    public CompleteSponsorshipValidator()
    {
        RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الإنهاء مطلوب.").MaximumLength(500);
        // RVF: a month outside 2000-2100 is a typing mistake, never a real last month.
        RuleFor(c => c.LastMonth).Must(m => m is null || m.Value.Year is >= 2000 and <= 2100).WithMessage("أدخل شهرًا صحيحًا.");
    }
}

/// <summary>Finance.Sponsorships.Manage. Manual completion (plan §2): the remaining unpaid installments are Waived, with a
/// reason; refused while installments are unpaid unless <c>WaiveRemaining</c> is true (409 <c>Sponsorship.HasUnpaid</c>), and
/// while a payment is pending. BS-A5: old credit no longer blocks it (decision 6 - it stays as history). The only way an
/// open-ended sponsorship ends besides Cancel.</summary>
internal sealed class CompleteSponsorshipHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider) : ICommandHandler<CompleteSponsorshipCommand>
{
    public async Task<Result> HandleAsync(CompleteSponsorshipCommand command, CancellationToken ct = default)
    {
        SponsorshipState? state = await SponsorshipLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure(SponsorshipErrors.NotFound);
        }

        if (state.Sponsorship.IsMonthly)
        {
            // SPM (M4): a Monthly sponsorship never runs the installment logic.
            Result monthly = await MonthlyLifecycle.EndAsync(db, state.Sponsorship, command.Reason, command.LastMonth ?? MonthlyLifecycle.Today(timeProvider), MonthlyUser.Id(currentUser), timeProvider, ct);
            if (monthly.IsSuccess)
            {
                await ProgramLinks.SyncAsync(db, state.Sponsorship, OrganizationCalendar.Today(timeProvider), MonthlyUser.Id(currentUser), timeProvider, ct);
            }

            return monthly;
        }

        if (state.Sponsorship.Status is not (SponsorshipStatus.Active or SponsorshipStatus.Suspended))
        {
            return Result.Failure(SponsorshipErrors.InvalidTransition);
        }

        if (await SponsorshipQueries.HasPendingPaymentAsync(db, fundContext, state.Sponsorship.Id, ct))
        {
            return Result.Failure(SponsorshipErrors.HasPendingPayments);
        }

        bool unpaid = state.Installments.Any(i => i.State is InstallmentState.Open or InstallmentState.Suspended && i.PaidAmount < i.ExpectedAmount);
        if (!command.WaiveRemaining && unpaid)
        {
            return Result.Failure(SponsorshipErrors.HasUnpaid);
        }

        foreach (SponsorshipInstallment i in state.Installments.Where(i => i.State is InstallmentState.Open or InstallmentState.Suspended && i.PaidAmount < i.ExpectedAmount))
        {
            i.Waive();
        }

        Result completeResult = state.Sponsorship.Complete(command.Reason.Trim(), timeProvider.GetUtcNow().UtcDateTime);
        if (completeResult.IsFailure)
        {
            return completeResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>SPM: the acting employee's id for a month-based write.</summary>
internal static class MonthlyUser
{
    public static Guid Id(ICurrentUser currentUser) => Guid.Parse(currentUser.UserId!);
}
