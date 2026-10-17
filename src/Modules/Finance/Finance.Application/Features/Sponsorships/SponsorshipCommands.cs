using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Lookups;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Domain.Sponsorships;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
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

    public static (IntervalUnit Unit, int Count) Interval(string preset, string? unit, int? count)
    {
        SponsorshipPreset p = EnumInput.TryParseDefined(preset, out SponsorshipPreset parsed) ? parsed : SponsorshipPreset.Monthly;
        IntervalUnit u = unit is not null && EnumInput.TryParseDefined(unit, out IntervalUnit pu) ? pu : IntervalUnit.Month;
        return SponsorshipScheduleBuilder.Interval(p, u, count ?? 1);
    }

    public static void Rules<T>(
        AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, decimal>> amount, System.Linq.Expressions.Expression<Func<T, string>> preset,
        Func<T, string> presetOf, Func<T, string?> unitOf, Func<T, int?> countOf, Func<T, DateOnly> startOf, Func<T, DateOnly> endOf,
        System.Linq.Expressions.Expression<Func<T, string?>> purpose, System.Linq.Expressions.Expression<Func<T, string?>> notes)
    {
        v.RuleFor(amount).GreaterThan(0).WithMessage("مبلغ الكفالة يجب أن يكون أكبر من صفر.");
        v.RuleFor(amount).LessThanOrEqualTo(100_000_000m).WithMessage("مبلغ الكفالة لا يتجاوز 100,000,000.");
        v.RuleFor(amount).PrecisionScale(18, 2, true).WithMessage("مبلغ الكفالة لا يتجاوز منزلتين عشريتين.");
        v.RuleFor(preset).Must(PresetIsValid).WithMessage("نوع الدورة يجب أن يكون Weekly أو Monthly أو Quarterly أو SemiAnnual أو Yearly أو Custom.");
        v.RuleFor(x => x).Must(x => presetOf(x) != nameof(SponsorshipPreset.Custom)
                || unitOf(x) is not null && EnumInput.TryParseDefined(unitOf(x), out IntervalUnit _) && countOf(x) is >= 1 and <= 366)
            .WithMessage("الدورة المخصصة تحتاج وحدة (Day/Week/Month/Year) وعددًا بين 1 و366.");
        v.RuleFor(x => x).Must(x => endOf(x) >= startOf(x)).WithMessage("تاريخ النهاية يجب أن يكون في تاريخ البداية أو بعده.");
        v.RuleFor(purpose).MaximumLength(500);
        v.RuleFor(notes).MaximumLength(1000);
    }
}

/// <summary>The party checks and the fund/category defaults, in one place (plan §2 "Sponsorship create").</summary>
internal static class SponsorshipChecks
{
    /// <summary>D-FIN-2: the sponsor is a supplier row that exists, is active and is not a Vendor (409
    /// <c>Sponsorship.SponsorNotDonor</c>); the beneficiary exists and is active (409 <c>Sponsorship.BeneficiaryInactive</c>).</summary>
    /// <remarks>BS-A4: the beneficiary goes through <see cref="BeneficiaryLinkGuard"/> on <paramref name="db"/> (the shared
    /// lock a beneficiary delete waits for).</remarks>
    public static async Task<Result> PartiesAsync(
        FinanceDbContext db, ISupplierDirectory suppliers, IBeneficiaryDirectory beneficiaries, Guid sponsorId, Guid beneficiaryId, CancellationToken ct)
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

        return await BeneficiaryLinkGuard.CheckAsync(db, beneficiaries, beneficiaryId, ct) switch
        {
            BeneficiaryLinkState.NotFound => Result.Failure(TransactionErrors.BeneficiaryNotFound),
            BeneficiaryLinkState.Inactive => Result.Failure(SponsorshipErrors.BeneficiaryInactive),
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
        RuleFor(c => c.BeneficiaryId).NotEmpty();
        SponsorshipInput.Rules(this, c => c.Amount, c => c.Preset, c => c.Preset, c => c.IntervalUnit, c => c.IntervalCount,
            c => c.StartDate, c => c.EndDate, c => c.Purpose, c => c.Notes);
    }
}

/// <summary>Finance.Sponsorships.Manage. A Draft sponsorship (<c>SPN_</c>). The schedule is generated at activation; its
/// size is checked now (≤ 600 installments, 400 otherwise).</summary>
internal sealed class CreateSponsorshipHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers, IBeneficiaryDirectory beneficiaries)
    : ICommandHandler<CreateSponsorshipCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateSponsorshipCommand command, CancellationToken ct = default)
    {
        Result parties = await SponsorshipChecks.PartiesAsync(db, suppliers, beneficiaries, command.SponsorSupplierId, command.BeneficiaryId, ct);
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
        if (SponsorshipScheduleBuilder.Build(command.StartDate, command.EndDate, unit, count, command.Amount).Count > Sponsorship.MaxInstallments)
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
        var sponsorship = Sponsorship.Create(
            number, command.SponsorSupplierId, command.BeneficiaryId, fc.Value.FundId, fc.Value.CategoryId, command.Amount, unit, count,
            EnumInput.TryParseDefined(command.Preset, out SponsorshipPreset p) ? p : SponsorshipPreset.Custom,
            command.StartDate, command.EndDate, command.Purpose, command.Notes, Guid.Parse(currentUser.UserId!));
        db.Sponsorships.Add(sponsorship);
        await db.SaveChangesAsync(ct);
        return Result.Success(sponsorship.Id);
    }
}

internal sealed class UpdateSponsorshipValidator : AbstractValidator<UpdateSponsorshipCommand>
{
    public UpdateSponsorshipValidator()
    {
        RuleFor(c => c.SponsorSupplierId).NotEmpty();
        RuleFor(c => c.BeneficiaryId).NotEmpty();
        SponsorshipInput.Rules(this, c => c.Amount, c => c.Preset, c => c.Preset, c => c.IntervalUnit, c => c.IntervalCount,
            c => c.StartDate, c => c.EndDate, c => c.Purpose, c => c.Notes);
    }
}

/// <summary>Finance.Sponsorships.Manage. A Draft is editable (409 <c>Sponsorship.InvalidTransition</c> otherwise), with the
/// same checks as create.</summary>
internal sealed class UpdateSponsorshipHandler(
    FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IBeneficiaryDirectory beneficiaries)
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

        Result parties = await SponsorshipChecks.PartiesAsync(db, suppliers, beneficiaries, command.SponsorSupplierId, command.BeneficiaryId, ct);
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
        if (SponsorshipScheduleBuilder.Build(command.StartDate, command.EndDate, unit, count, command.Amount).Count > Sponsorship.MaxInstallments)
        {
            return Result.Failure(SponsorshipErrors.TooManyInstallments);
        }

        s.UpdateDraft(command.SponsorSupplierId, command.BeneficiaryId, fc.Value.FundId, fc.Value.CategoryId, command.Amount, unit, count,
            EnumInput.TryParseDefined(command.Preset, out SponsorshipPreset p) ? p : SponsorshipPreset.Custom,
            command.StartDate, command.EndDate, command.Purpose, command.Notes);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Sponsorships.Manage. Draft → Active: the sponsor and the beneficiary are checked again (both must still be
/// active), and the whole schedule is generated (<see cref="SponsorshipScheduleBuilder"/>).</summary>
internal sealed class ActivateSponsorshipHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider, ISupplierDirectory suppliers,
    IBeneficiaryDirectory beneficiaries) : ICommandHandler<ActivateSponsorshipCommand>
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

        Result parties = await SponsorshipChecks.PartiesAsync(db, suppliers, beneficiaries, s.SponsorSupplierId, s.BeneficiaryId, ct);
        if (parties.IsFailure)
        {
            return parties;
        }

        IReadOnlyList<SchedulePeriod> periods = SponsorshipScheduleBuilder.Build(s.StartDate, s.EndDate, s.IntervalUnit, s.IntervalCount, s.Amount);
        if (periods.Count > Sponsorship.MaxInstallments)
        {
            return Result.Failure(SponsorshipErrors.TooManyInstallments);
        }

        foreach (SchedulePeriod p in periods)
        {
            db.SponsorshipInstallments.Add(SponsorshipInstallment.Create(s.Id, p.SeqNo, p.PeriodStart, p.PeriodEnd, p.DueDate, p.ExpectedAmount));
        }

        s.Activate(Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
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
/// Finance.Sponsorships.Manage (plan §2 Amend, O4/R7). Active only. A new amount from the effective date: every unpaid,
/// unstarted Open installment (<c>PaidAmount = 0</c>, <c>PeriodStart ≥ effectiveDate</c>) expects it; paid ones never change.
/// A later end date adds installments (continuing the schedule from its anchor); an earlier one cancels the unpaid
/// installments that start after it (409 <c>Sponsorship.PaidBeyondEnd</c> if any of those is paid). Then the live credit is
/// applied FIFO (O4). Locks: the sponsorship row, then its installments (S2).
/// </summary>
internal sealed class AmendSponsorshipHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider) : ICommandHandler<AmendSponsorshipCommand>
{
    public async Task<Result> HandleAsync(AmendSponsorshipCommand command, CancellationToken ct = default)
    {
        SponsorshipState? state = await SponsorshipLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure(SponsorshipErrors.NotFound);
        }

        Sponsorship s = state.Sponsorship;
        if (s.Status != SponsorshipStatus.Active)
        {
            return Result.Failure(SponsorshipErrors.InvalidTransition);
        }

        DateOnly endDate = command.EndDate ?? s.EndDate;
        if (command.EffectiveDate < s.StartDate || command.EffectiveDate > endDate)
        {
            return Result.Failure(SponsorshipErrors.EffectiveDateInvalid);
        }

        foreach (SponsorshipInstallment i in state.Installments.OrderBy(i => i.SeqNo))
        {
            if (i.PeriodStart > endDate)
            {
                // Beyond the new end: cancelled, unless money was already allocated to it.
                if (i.PaidAmount > 0)
                {
                    return Result.Failure(SponsorshipErrors.PaidBeyondEnd);
                }

                if (i.State != InstallmentState.Cancelled)
                {
                    i.Cancel();
                }

                continue;
            }

            // Within the (possibly extended) dates: a period an earlier shortening cancelled is open again, and every period
            // ends where the schedule says - the day before the next start, never after the end date.
            if (i.State == InstallmentState.Cancelled)
            {
                i.Reopen();
            }

            DateOnly naturalEnd = SponsorshipScheduleBuilder.StartOf(s.StartDate, s.IntervalUnit, s.IntervalCount, i.SeqNo).AddDays(-1);
            i.SetPeriodEnd(naturalEnd < endDate ? naturalEnd : endDate);

            if (i.State == InstallmentState.Open && i.PaidAmount == 0 && i.PeriodStart >= command.EffectiveDate)
            {
                i.SetExpected(command.Amount);
            }
        }

        // A later end date: continue the schedule from its anchor, after the last period ever generated.
        int generated = state.Installments.Count;
        IReadOnlyList<SchedulePeriod> extra = SponsorshipScheduleBuilder.Build(
            s.StartDate, endDate, s.IntervalUnit, s.IntervalCount, command.Amount, firstIndex: generated, firstSeqNo: generated + 1);
        if (generated + extra.Count > Sponsorship.MaxInstallments)
        {
            return Result.Failure(SponsorshipErrors.TooManyInstallments);
        }

        foreach (SchedulePeriod p in extra)
        {
            var installment = SponsorshipInstallment.Create(s.Id, p.SeqNo, p.PeriodStart, p.PeriodEnd, p.DueDate, p.ExpectedAmount);
            db.SponsorshipInstallments.Add(installment);
            state.Installments.Add(installment);
        }

        s.Amend(command.Amount, endDate);
        SponsorshipLedger.ApplyCredit(db, state, timeProvider.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Sponsorships.Manage. Active → Suspended from a date: every open installment due on or after it that is
/// not fully paid - partly paid included (FIN-FIX-1 C1) - is Suspended, keeping what it received (not expected, not
/// overdue - O6). The rule is <see cref="SponsorshipLedger.ParkUnpaid"/>.</summary>
internal sealed class SuspendSponsorshipHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider) : ICommandHandler<SuspendSponsorshipCommand>
{
    public async Task<Result> HandleAsync(SuspendSponsorshipCommand command, CancellationToken ct = default)
    {
        SponsorshipState? state = await SponsorshipLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure(SponsorshipErrors.NotFound);
        }

        if (state.Sponsorship.Status != SponsorshipStatus.Active)
        {
            return Result.Failure(SponsorshipErrors.InvalidTransition);
        }

        state.Sponsorship.Suspend(command.FromDate, timeProvider.GetUtcNow().UtcDateTime);
        SponsorshipLedger.ParkUnpaid(state);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Sponsorships.Manage. Suspended → Active: the suspended installments are Open again, and the live credit
/// is applied to them FIFO (R7).</summary>
internal sealed class ResumeSponsorshipHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider) : ICommandHandler<ResumeSponsorshipCommand>
{
    public async Task<Result> HandleAsync(ResumeSponsorshipCommand command, CancellationToken ct = default)
    {
        SponsorshipState? state = await SponsorshipLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure(SponsorshipErrors.NotFound);
        }

        if (state.Sponsorship.Status != SponsorshipStatus.Suspended)
        {
            return Result.Failure(SponsorshipErrors.InvalidTransition);
        }

        foreach (SponsorshipInstallment i in state.Installments.Where(i => i.State == InstallmentState.Suspended))
        {
            i.Reopen();
        }

        state.Sponsorship.Resume();
        SponsorshipLedger.ApplyCredit(db, state, timeProvider.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CancelSponsorshipValidator : AbstractValidator<CancelSponsorshipCommand>
{
    public CancelSponsorshipValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الإلغاء مطلوب.").MaximumLength(500);
}

/// <summary>Finance.Sponsorships.Manage. → Cancelled, with a reason: every future installment not fully paid - partly paid
/// included (FIN-FIX-1 C1) - is Cancelled, keeping what it received (<see cref="SponsorshipLedger.ParkUnpaid"/>); refused
/// while a payment is PendingApproval (409 <c>Sponsorship.HasPendingPayments</c>). Credit left over stays on the sponsorship
/// («رصيد دائن»); there is no refund path in v1 (R7 default).</summary>
internal sealed class CancelSponsorshipHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider) : ICommandHandler<CancelSponsorshipCommand>
{
    public async Task<Result> HandleAsync(CancelSponsorshipCommand command, CancellationToken ct = default)
    {
        SponsorshipState? state = await SponsorshipLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure(SponsorshipErrors.NotFound);
        }

        if (state.Sponsorship.Status is SponsorshipStatus.Completed or SponsorshipStatus.Cancelled)
        {
            return Result.Failure(SponsorshipErrors.InvalidTransition);
        }

        if (await SponsorshipQueries.HasPendingPaymentAsync(db, fundContext, state.Sponsorship.Id, ct))
        {
            return Result.Failure(SponsorshipErrors.HasPendingPayments);
        }

        state.Sponsorship.Cancel(command.Reason.Trim(), timeProvider.GetUtcNow().UtcDateTime);
        SponsorshipLedger.ParkUnpaid(state);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CompleteSponsorshipValidator : AbstractValidator<CompleteSponsorshipCommand>
{
    public CompleteSponsorshipValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الإنهاء مطلوب.").MaximumLength(500);
}

/// <summary>Finance.Sponsorships.Manage. Manual completion (plan §2): the remaining unpaid installments are Waived, with a
/// reason. R7 default: refused while credit remains or installments are unpaid unless <c>WaiveRemaining</c> is true (409
/// <c>Sponsorship.HasCredit</c> / <c>HasUnpaid</c>); refused while a payment is pending.</summary>
internal sealed class CompleteSponsorshipHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider) : ICommandHandler<CompleteSponsorshipCommand>
{
    public async Task<Result> HandleAsync(CompleteSponsorshipCommand command, CancellationToken ct = default)
    {
        SponsorshipState? state = await SponsorshipLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure(SponsorshipErrors.NotFound);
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
        if (!command.WaiveRemaining && state.Credit > 0)
        {
            return Result.Failure(SponsorshipErrors.HasCredit);
        }

        if (!command.WaiveRemaining && unpaid)
        {
            return Result.Failure(SponsorshipErrors.HasUnpaid);
        }

        foreach (SponsorshipInstallment i in state.Installments.Where(i => i.State is InstallmentState.Open or InstallmentState.Suspended && i.PaidAmount < i.ExpectedAmount))
        {
            i.Waive();
        }

        state.Sponsorship.Complete(command.Reason.Trim(), timeProvider.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
