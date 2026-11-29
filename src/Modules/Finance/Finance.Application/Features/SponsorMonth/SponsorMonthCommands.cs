using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Events;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Finance.Application.Features.Programs;
using Finance.Application.Features.Sponsorships;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Domain.Sponsorships;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.SponsorMonth;

internal sealed class RecordSponsorPaymentValidator : AbstractValidator<RecordSponsorPaymentCommand>
{
    public RecordSponsorPaymentValidator()
    {
        TransactionInput.Amount(this, c => c.Amount);
        TransactionInput.Texts(this, c => c.PaymentMethod, c => c.Reference, c => c.Notes);
        RuleFor(c => c.AccountId).NotEmpty().WithMessage("اختر الحساب.");
        RuleFor(c => c.SupplierId).NotEmpty().WithMessage("اختر الكافل.");
        RuleFor(c => c.MonthAmount).GreaterThanOrEqualTo(0).PrecisionScale(18, 2, true).WithMessage("أدخل مبلغًا صحيحًا.");
        RuleFor(c => c.Month).NotNull().When(c => c.MonthAmount > 0).WithMessage("اختر الشهر.");
    }
}

/// <summary>
/// SPM «تسجيل دفعة» (plan §3.3, R6, M3): ONE Income from the sponsor - fund = the account's fund, the «كفالات» category,
/// <c>IsSponsorPayment</c>, no SponsorshipId - submitted PendingApproval (the existing workflow), plus 0-1 month credit. The
/// month part is ≤ the payment (<c>Sponsorship.AmountExceedsPayment</c>) and ≤ the month's available = required − counted −
/// pending (<c>Sponsorship.AmountExceedsRemaining</c>); the rest is the sponsor's balance once approved. The credit counts
/// only when the income is approved (D-3). Finance.Sponsorships.RecordPayment.
/// </summary>
internal sealed class RecordSponsorPaymentHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers, TimeProvider clock)
    : ICommandHandler<RecordSponsorPaymentCommand, SponsorPaymentResult>
{
    public async Task<Result<SponsorPaymentResult>> HandleAsync(RecordSponsorPaymentCommand command, CancellationToken ct = default)
    {
        Result sponsor = await SponsorMonthChecks.SponsorAsync(suppliers, command.SupplierId, ct);
        if (sponsor.IsFailure)
        {
            return sponsor.Error;
        }

        if (command.Date > OrganizationCalendar.Today(clock))
        {
            return FinanceErrors.FutureDate;
        }

        if (command.MonthAmount > command.Amount)
        {
            return SponsorshipErrors.AmountExceedsPayment;
        }

        Result<ResolvedAccount> account = await TransactionRules.ResolveAccountAsync(db, fundContext, command.AccountId, ct);
        if (account.IsFailure)
        {
            return account.Error;
        }

        ResolvedAccount a = account.Value!;
        if (!a.IsActive)
        {
            return FinanceErrors.AccountInactive;
        }

        if (!a.FundIsActive)
        {
            return FinanceErrors.FundInactive;
        }

        PaymentMethod? method = TransactionInput.Method(command.PaymentMethod);
        Result methodCheck = TransactionRules.CheckPaymentMethod(method, a.Type);
        if (methodCheck.IsFailure)
        {
            return methodCheck.Error;
        }

        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, a.FundId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        // RVF (H3) / RVF-LOW (A2): the sponsor key only after the fund scope passed (a caller outside the fund never holds
        // another fund's sponsor key), and before the month's available is read.
        await SponsorLock.AcquireAsync(db, command.SupplierId, ct);
        if (command.MonthAmount > 0)
        {
            Result fits = await SponsorMonthChecks.FitsMonthAsync(db, fundContext, command.SupplierId, command.Month!.Value, command.MonthAmount, ct);
            if (fits.IsFailure)
            {
                return fits.Error;
            }
        }

        Result<(Guid FundId, Guid CategoryId)> fc = await SponsorshipChecks.FundAndCategoryAsync(db, fundContext, a.FundId, null, ct);
        if (fc.IsFailure)
        {
            return fc.Error;
        }

        var recorder = Guid.Parse(currentUser.UserId!);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        string number = await DocumentNumbering.NextAsync(db, "inc", "INC", ct);
        Result<FinancialTransaction> income = FinancialTransaction.NewIncome(
            number, command.Date, command.Amount, a.Id, a.FundId, a.FundKind, fc.Value.CategoryId, method, command.SupplierId, null,
            command.Reference, command.Notes, null, null, null, recorder);
        if (income.IsFailure)
        {
            return income.Error;
        }

        FinancialTransaction payment = income.Value!;
        Result marked = payment.MarkSponsorPayment();
        if (marked.IsFailure)
        {
            return marked.Error;
        }

        Result submitted = payment.Submit(recorder, now);
        if (submitted.IsFailure)
        {
            return submitted.Error;
        }

        db.FinancialTransactions.Add(payment);
        Guid? creditId = null;
        if (command.MonthAmount > 0)
        {
            Result<SponsorMonthCredit> credit = SponsorMonthCredit.Create(
                command.SupplierId, command.Month!.Value, command.MonthAmount, SponsorCreditSource.Payment, payment.Id, a.FundId, recorder, now);
            if (credit.IsFailure)
            {
                return credit.Error;
            }

            db.SponsorMonthCredits.Add(credit.Value!);
            creditId = credit.Value!.Id;
        }

        await db.SaveChangesAsync(ct);
        return new SponsorPaymentResult(payment.Id, payment.Number, creditId);
    }
}

internal sealed class ApplySponsorBalanceValidator : AbstractValidator<ApplySponsorBalanceCommand>
{
    public ApplySponsorBalanceValidator()
    {
        RuleFor(c => c.SupplierId).NotEmpty().WithMessage("اختر الكافل.");
        RuleFor(c => c.Amount).GreaterThan(0).PrecisionScale(18, 2, true).WithMessage("أدخل مبلغًا أكبر من صفر.");
    }
}

/// <summary>SPM «خصم من الرصيد» (plan §3.3): a Balance credit, ≤ the sponsor's balance (<c>Sponsorship.AmountExceedsBalance</c>)
/// and ≤ the month's available (M3). Finance.Sponsorships.Manage.</summary>
internal sealed class ApplySponsorBalanceHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers, TimeProvider clock)
    : ICommandHandler<ApplySponsorBalanceCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(ApplySponsorBalanceCommand command, CancellationToken ct = default)
    {
        Result sponsor = await SponsorMonthChecks.SponsorAsync(suppliers, command.SupplierId, ct);
        if (sponsor.IsFailure)
        {
            return sponsor.Error;
        }

        // RVF-LOW (A2): scope before the sponsor key - a named fund is checked now; a caller with no fund at all stops here.
        if (command.FundId is Guid namedFund)
        {
            Result named = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, namedFund, ct);
            if (named.IsFailure)
            {
                return named.Error;
            }
        }
        else if (!fundContext.HasAllFunds && fundContext.AccessibleFundIds.Count == 0)
        {
            return FinanceErrors.FundNotFound;
        }

        await SponsorLock.AcquireAsync(db, command.SupplierId, ct); // RVF (H3): before the balance is read
        SponsorMonthData data = await SponsorMonthData.LoadAsync(db, fundContext, null, command.SupplierId, ct);
        // RVF: the balance across every fund (the scoped read can miss a credit stamped in another fund).
        if (command.Amount > Math.Min(data.Balance(command.SupplierId), await SponsorPaymentReversal.OrgWideBalanceAsync(db, command.SupplierId, null, ct)))
        {
            return SponsorshipErrors.AmountExceedsBalance;
        }

        Result fits = SponsorMonthChecks.Fits(data, command.SupplierId, command.Month, command.Amount);
        if (fits.IsFailure)
        {
            return fits.Error;
        }

        Guid? fundId = command.FundId
            ?? data.Payments.Where(p => p.Counted).OrderByDescending(p => p.Date).ThenByDescending(p => p.AtUtc).Select(p => (Guid?)p.FundId).FirstOrDefault()
            ?? await db.Funds.Where(f => f.Kind == FundKind.General).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);
        if (fundId is null)
        {
            return FinanceErrors.FundInactive;
        }

        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId.Value, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Result<SponsorMonthCredit> credit = SponsorMonthCredit.Create(
            command.SupplierId, command.Month, command.Amount, SponsorCreditSource.Balance, null, fundId.Value, Guid.Parse(currentUser.UserId!),
            clock.GetUtcNow().UtcDateTime);
        if (credit.IsFailure)
        {
            return credit.Error;
        }

        db.SponsorMonthCredits.Add(credit.Value!);
        await db.SaveChangesAsync(ct);
        return credit.Value!.Id;
    }
}

/// <summary>SPM «إلغاء الحساب»: the credit is cancelled (its money is back in the balance). Out of the caller's funds = 404.
/// Finance.Sponsorships.Manage.</summary>
internal sealed class CancelSponsorCreditHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<CancelSponsorCreditCommand>
{
    public async Task<Result> HandleAsync(CancelSponsorCreditCommand command, CancellationToken ct = default)
    {
        // RVF (H3) / RVF-LOW (A2): an untracked read gives the sponsor and the fund; out of scope stops before the sponsor key;
        // then the key, then the tracked credit.
        var peek = await db.SponsorMonthCredits.AsNoTracking().Where(c => c.Id == command.Id)
            .Select(c => new { c.SupplierId, c.FundId }).FirstOrDefaultAsync(ct);
        if (peek is null || !fundContext.CanAccess(peek.FundId))
        {
            return SponsorshipErrors.CreditNotFound;
        }

        await SponsorLock.AcquireAsync(db, peek.SupplierId, ct);

        SponsorMonthCredit? credit = await db.SponsorMonthCredits.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (credit is null || !fundContext.CanAccess(credit.FundId))
        {
            return SponsorshipErrors.CreditNotFound;
        }

        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, credit.FundId, ct);
        if (scope.IsFailure)
        {
            return SponsorshipErrors.CreditNotFound;
        }

        Result cancelled = credit.Cancel(Guid.Parse(currentUser.UserId!), clock.GetUtcNow().UtcDateTime);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CreateMonthlySponsorshipValidator : AbstractValidator<CreateMonthlySponsorshipCommand>
{
    public CreateMonthlySponsorshipValidator()
    {
        RuleFor(c => c.SponsorSupplierId).NotEmpty().WithMessage("اختر الكافل.");
        RuleFor(c => c.FamilyId).NotEmpty().WithMessage("اختر المستفيد.");
        RuleFor(c => c.MonthlyAmount).GreaterThan(0).WithMessage("أدخل المبلغ الشهري.")
            .LessThanOrEqualTo(10_000_000m).PrecisionScale(18, 2, true).WithMessage("أدخل مبلغًا صحيحًا.");
        RuleFor(c => c.EndMonth).Must((c, end) => end is null || new DateOnly(end.Value.Year, end.Value.Month, 1) >= new DateOnly(c.StartMonth.Year, c.StartMonth.Month, 1))
            .WithMessage("شهر النهاية قبل شهر البداية.");
        RuleFor(c => c.Notes).MaximumLength(1000);
    }
}

/// <summary>
/// SPM (plan §3.1-3.2, §4.3): a Monthly sponsorship, Active at once (no schedule). The parties go through the BS-A4/FAM-A3
/// guards (<see cref="SponsorshipChecks.PartiesAsync"/>); a need line through <see cref="ISponsorshipNeedDirectory.CheckAsync"/>
/// (in the household, sponsorable, open - M1; without Health a sensitive line reads as not in the household). With
/// <c>MarkNeedSponsored</c> the <see cref="SponsorshipNeedSponsored"/> event goes on the outbox in this transaction (D-9b).
/// Finance.Sponsorships.Manage.
/// </summary>
internal sealed class CreateMonthlySponsorshipHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers, IFamilyDirectory families,
    ISponsorshipNeedDirectory needs, TimeProvider clock) : ICommandHandler<CreateMonthlySponsorshipCommand, CreatedSponsorship>
{
    public async Task<Result<CreatedSponsorship>> HandleAsync(CreateMonthlySponsorshipCommand command, CancellationToken ct = default)
    {
        Result parties = await SponsorshipChecks.PartiesAsync(db, suppliers, families, command.SponsorSupplierId, command.FamilyId, command.BeneficiaryId, ct);
        if (parties.IsFailure)
        {
            return parties.Error;
        }

        if (command.NeedLineId is Guid lineId)
        {
            SponsorshipNeedCheck check = await needs.CheckAsync(lineId, command.FamilyId, SponsorMonthAccess.Health(currentUser), ct);
            Error? error = check switch
            {
                SponsorshipNeedCheck.Ok => null,
                SponsorshipNeedCheck.NotSponsorable => SponsorshipErrors.NeedNotSponsorable,
                SponsorshipNeedCheck.Closed => SponsorshipErrors.NeedClosed,
                _ => SponsorshipErrors.NeedNotInFamily,
            };
            if (error is not null)
            {
                return error;
            }
        }

        Result<(Guid FundId, Guid CategoryId)> fc = await SponsorshipChecks.FundAndCategoryAsync(db, fundContext, command.FundId, command.CategoryId, ct);
        if (fc.IsFailure)
        {
            return fc.Error;
        }

        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fc.Value.FundId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        var by = Guid.Parse(currentUser.UserId!);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        string number = await DocumentNumbering.NextAsync(db, "spn", "SPN", ct);
        Result<Sponsorship> created = Sponsorship.CreateMonthly(
            number, command.SponsorSupplierId, command.FamilyId, command.BeneficiaryId, fc.Value.FundId, fc.Value.CategoryId, command.MonthlyAmount,
            command.StartMonth, command.EndMonth, command.NeedLineId, command.Notes, by, now);
        if (created.IsFailure)
        {
            return created.Error;
        }

        Sponsorship s = created.Value!;
        db.Sponsorships.Add(s);
        db.SponsorshipAmounts.Add(SponsorshipAmount.Create(s.Id, s.StartMonth!.Value, command.MonthlyAmount, by, now));
        if (command.MarkNeedSponsored && command.NeedLineId is Guid need)
        {
            db.Outbox().Enqueue(new SponsorshipNeedSponsored(Guid.CreateVersion7(), clock.GetUtcNow(), need, command.FamilyId, s.Id, s.Number));
        }

        await db.SaveChangesAsync(ct);
        await ProgramLinks.SyncAsync(db, s, OrganizationCalendar.Today(clock), by, clock, ct);
        return new CreatedSponsorship(s.Id, s.Number);
    }
}

/// <summary>SPM: the checks the month writes share.</summary>
internal static class SponsorMonthChecks
{
    /// <summary>The sponsor exists and is not a Vendor (D-FIN-2).</summary>
    public static async Task<Result> SponsorAsync(ISupplierDirectory suppliers, Guid supplierId, CancellationToken ct)
    {
        SupplierRef? sponsor = (await suppliers.GetAsync([supplierId], ct)).FirstOrDefault();
        if (sponsor is null)
        {
            return Result.Failure(SponsorshipErrors.SponsorNotFound);
        }

        return sponsor.SupplierType == "Vendor" ? Result.Failure(SponsorshipErrors.SponsorNotDonor) : Result.Success();
    }

    public static async Task<Result> FitsMonthAsync(
        FinanceDbContext db, IFundContext fundContext, Guid supplierId, DateOnly month, decimal amount, CancellationToken ct) =>
        Fits(await SponsorMonthData.LoadAsync(db, fundContext, null, supplierId, ct), supplierId, month, amount);

    /// <summary>M3: a month takes at most required − counted − pending.</summary>
    public static Result Fits(SponsorMonthData data, Guid supplierId, DateOnly month, decimal amount)
    {
        DateOnly m = SponsorMonthRules.MonthOf(month);
        decimal available = SponsorMonthRules.Available(data.Required(supplierId, m), data.Paid(supplierId, m), data.PendingCredits(supplierId, m));
        return amount > available ? Result.Failure(SponsorshipErrors.AmountExceedsRemaining) : Result.Success();
    }
}
