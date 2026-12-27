using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Loans;
using Finance.Contracts.Transactions;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Loans;
using Finance.Domain.Settings;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Loans;

// Rev. 2 L3 - the loan lifecycle (§3.1): register (with a new borrower inline), edit, concurrent approval, cancel, payout
// request. A loan belongs to the loan fund, so every loan read and write is fund-scoped (404 outside scope); the payout
// and collection documents follow every v1 money rule (TransactionRules + the submit balance reservation).

internal static class LoanInputRules
{
    public static void Guarantor<T>(AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, GuarantorInput?>> guarantor)
    {
        v.RuleFor(guarantor).Must(g => g is null || !string.IsNullOrWhiteSpace(g.Name) && g.Name.Length <= 150)
            .WithMessage("اسم الضامن مطلوب (حتى 150 حرفًا).");
        v.RuleFor(guarantor).Must(g => g is null || g.NationalId is null || LoanMath.IsNationalId(g.NationalId))
            .WithMessage("الرقم القومي للضامن 14 رقمًا بالضبط.");
        v.RuleFor(guarantor).Must(g => g is null || g.Phone is null || g.Phone.Length <= 20).WithMessage("هاتف الضامن حتى 20 حرفًا.");
    }
}

internal sealed class RegisterLoanValidator : AbstractValidator<RegisterLoanCommand>
{
    public RegisterLoanValidator()
    {
        RuleFor(c => c).Must(c => c.BorrowerId is not null ^ c.NewBorrower is not null)
            .OverridePropertyName("BorrowerId").WithMessage("اختر مستفيدًا مسجلًا أو أدخل بيانات مستفيد جديد (واحد فقط).");
        RuleFor(c => c.ProductId).NotEmpty().WithMessage("نوع التمويل مطلوب.");
        RuleFor(c => c.ProjectId).NotEmpty().WithMessage("المشروع مطلوب.");
        RuleFor(c => c.RegistrationDate).NotEmpty().WithMessage("تاريخ التسجيل مطلوب.");
        RuleFor(c => c.Notes).MaximumLength(1000);
        LoanInputRules.Guarantor(this, c => c.Guarantor);
        When(c => c.NewBorrower is not null, () =>
        {
            RuleFor(c => c.NewBorrower!.FullName).NotEmpty().MaximumLength(150).OverridePropertyName("NewBorrower.FullName").WithMessage("اسم المستفيد مطلوب.");
            RuleFor(c => c.NewBorrower!.NationalId).Must(LoanMath.IsNationalId).OverridePropertyName("NewBorrower.NationalId").WithMessage("الرقم القومي 14 رقمًا بالضبط.");
            RuleFor(c => c.NewBorrower!.Phone).MaximumLength(20).OverridePropertyName("NewBorrower.Phone");
            RuleFor(c => c.NewBorrower!.CenterId).NotEmpty().OverridePropertyName("NewBorrower.CenterId").WithMessage("المركز مطلوب.");
            RuleFor(c => c.NewBorrower!.VillageId).NotEmpty().OverridePropertyName("NewBorrower.VillageId").WithMessage("القرية مطلوبة.");
        });
    }
}

internal sealed class UpdateLoanValidator : AbstractValidator<UpdateLoanCommand>
{
    public UpdateLoanValidator()
    {
        RuleFor(c => c.ProjectId).NotEmpty().WithMessage("المشروع مطلوب.");
        RuleFor(c => c.RegistrationDate).NotEmpty().WithMessage("تاريخ التسجيل مطلوب.");
        RuleFor(c => c.Notes).MaximumLength(1000);
        LoanInputRules.Guarantor(this, c => c.Guarantor);
    }
}

internal sealed class CancelLoanValidator : AbstractValidator<CancelLoanCommand>
{
    public CancelLoanValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الإلغاء مطلوب.").MaximumLength(500);
}

internal sealed class RequestLoanPayoutValidator : AbstractValidator<RequestLoanPayoutCommand>
{
    public RequestLoanPayoutValidator()
    {
        RuleFor(c => c.AccountId).NotEmpty().When(c => !c.AsDraft).WithMessage("اختر الخزينة أو الحساب.");
        RuleFor(c => c.PaymentMethod).Must(TransactionInput.MethodIsValid).WithMessage("طريقة الدفع يجب أن تكون Cash أو BankTransfer أو Cheque أو Card أو MobileWallet.");
        RuleFor(c => c.Reference).MaximumLength(100);
    }
}

/// <summary>Shared registration checks: the loan fund, the active product and project, the execution date.</summary>
internal static class LoanRules
{
    /// <summary>D-R2-8: the one active loan fund (409 <c>Loan.FundMissing</c> if none). <paramref name="stoppedToo"/>: a report reads a
    /// stopped one as well.</summary>
    public static async Task<Result<Guid>> LoanFundAsync(FinanceDbContext db, CancellationToken ct, bool stoppedToo = false)
    {
        Guid? fund = await db.Funds.Where(f => f.Kind == FundKind.Loan && (f.IsActive || stoppedToo)).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);
        return fund is Guid id ? Result.Success(id) : Result.Failure<Guid>(LoanErrors.FundMissing);
    }

    public static async Task<Result> ActiveProjectAsync(FinanceDbContext db, Guid projectId, CancellationToken ct)
    {
        bool? active = await db.LoanProjects.Where(p => p.Id == projectId).Select(p => (bool?)p.IsActive).FirstOrDefaultAsync(ct);
        return active switch
        {
            null => Result.Failure(LoanErrors.ProjectNotFound),
            false => Result.Failure(LoanErrors.ProjectInactive),
            _ => Result.Success(),
        };
    }

    /// <summary>SR-5.6 / D-R2-12: the override, else registration + the days-to-execution setting.</summary>
    public static async Task<DateOnly> ExecutionDateAsync(FinanceDbContext db, DateOnly registrationDate, DateOnly? executionOverride, CancellationToken ct) =>
        executionOverride ?? registrationDate.AddDays(await FinanceSettingsReader.GetIntAsync(db, FinanceSettingKeys.LoansDaysToExecution, 0, ct));

    /// <summary>D-R2-6: a borrower who already holds an Active or PayoutPending loan gets a concurrent loan. Counted over the
    /// whole loan fund (the caller scope-checked that fund).</summary>
    public static Task<bool> HasOpenLoanAsync(FinanceDbContext db, IFundContext fundContext, Guid borrowerId, Guid? excludeLoanId, CancellationToken ct) =>
        db.Loans.ApplyFundScope(fundContext).AnyAsync(
            l => l.BorrowerId == borrowerId && l.Id != excludeLoanId && (l.Status == LoanStatus.Active || l.Status == LoanStatus.PayoutPending), ct);
}

/// <summary>Finance.Loans.Manage. §3.1 Register: the borrower (existing and active, or new inline), the active product
/// (then locked, SR-5.5), the active project, the dates, the copied terms and the concurrent rule.</summary>
internal sealed class RegisterLoanHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider, IFamilyDirectory beneficiaries)
    : ICommandHandler<RegisterLoanCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(RegisterLoanCommand command, CancellationToken ct = default)
    {
        Result<LoanRegistration> prepared = await LoanRegistration.PrepareAsync(db, fundContext, timeProvider, beneficiaries, command, ct);
        if (prepared.IsFailure)
        {
            return Result.Failure<Guid>(prepared.Error);
        }

        LoanRegistration r = prepared.Value!;
        string number = await DocumentNumbering.NextAsync(db, "ln", "LN", ct);
        Result<Loan> loanResult = Loan.Register(
            number, r.BorrowerId, r.Product, command.ProjectId, r.FundId, command.RegistrationDate, command.ExecutionDateOverride, r.ExecutionDate,
            command.Guarantor?.Name.Trim(), command.Guarantor?.NationalId, command.Guarantor?.Phone?.Trim(), command.Notes?.Trim(), r.Concurrent,
            Guid.Parse(currentUser.UserId!));
        if (loanResult.IsFailure)
        {
            return loanResult.Error;
        }

        Loan loan = loanResult.Value!;
        r.Product.Lock();
        db.Add(loan);
        await db.SaveChangesAsync(ct);
        return Result.Success(loan.Id);
    }
}

/// <summary>What a registration resolved: the loan fund, the active product, the borrower (existing or created inline), the
/// concurrent flag (D-R2-6) and the execution date. Shared by the register and the opening-loan entry.</summary>
internal sealed record LoanRegistration(Guid FundId, LoanProduct Product, Guid BorrowerId, bool Concurrent, DateOnly ExecutionDate)
{
    public static async Task<Result<LoanRegistration>> PrepareAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, IFamilyDirectory beneficiaries, RegisterLoanCommand command,
        CancellationToken ct)
    {
        if (command.RegistrationDate > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure<LoanRegistration>(FinanceErrors.FutureDate);
        }

        Result<Guid> fund = await LoanRules.LoanFundAsync(db, ct);
        if (fund.IsFailure)
        {
            return Result.Failure<LoanRegistration>(fund.Error);
        }

        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fund.Value, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<LoanRegistration>(scope.Error);
        }

        // Before the read: a second first loan waits here, then finds the product locked and the terms no edit can change.
        await LoanProductLock.LockAsync(db, command.ProductId, ct);
        LoanProduct? product = await db.LoanProducts.FirstOrDefaultAsync(p => p.Id == command.ProductId, ct);
        if (product is null)
        {
            return Result.Failure<LoanRegistration>(LoanErrors.ProductNotFound);
        }

        if (!product.IsActive)
        {
            return Result.Failure<LoanRegistration>(LoanErrors.ProductInactive);
        }

        Result project = await LoanRules.ActiveProjectAsync(db, command.ProjectId, ct);
        if (project.IsFailure)
        {
            return Result.Failure<LoanRegistration>(project.Error);
        }

        Guid borrowerId;
        bool concurrent = false;
        if (command.NewBorrower is NewBorrowerInput nb)
        {
            Result<Borrower> created = await BorrowerRules.CreateAsync(
                db, beneficiaries, nb.FullName, nb.NationalId, nb.Phone, nb.CenterId, nb.VillageId, nb.FamilyId, nb.Notes, ct);
            if (created.IsFailure)
            {
                return Result.Failure<LoanRegistration>(created.Error);
            }

            borrowerId = created.Value!.Id;
        }
        else
        {
            var borrower = await db.Borrowers.Where(b => b.Id == command.BorrowerId).Select(b => new { b.Id, b.IsActive }).FirstOrDefaultAsync(ct);
            if (borrower is null)
            {
                return Result.Failure<LoanRegistration>(LoanErrors.BorrowerNotFound);
            }

            if (!borrower.IsActive)
            {
                return Result.Failure<LoanRegistration>(LoanErrors.BorrowerInactive);
            }

            borrowerId = borrower.Id;
            concurrent = await LoanRules.HasOpenLoanAsync(db, fundContext, borrowerId, null, ct);
        }

        DateOnly execution = await LoanRules.ExecutionDateAsync(db, command.RegistrationDate, command.ExecutionDateOverride, ct);
        return Result.Success(new LoanRegistration(fund.Value, product, borrowerId, concurrent, execution));
    }
}

internal sealed class RegisterOpeningLoanValidator : AbstractValidator<RegisterOpeningLoanCommand>
{
    public RegisterOpeningLoanValidator()
    {
        RuleFor(c => c.ToRegister()).SetValidator(new RegisterLoanValidator()).OverridePropertyName("Loan");
        RuleFor(c => c.CollectedToDate).GreaterThanOrEqualTo(0).Must(LoanOpeningRules.HasTwoDecimals)
            .WithMessage("المحصَّل حتى الآن رقم موجب بخانتين عشريتين على الأكثر.");
        RuleFor(c => c.AsOfDate).NotEmpty().WithMessage("تاريخ «حتى» مطلوب.");
    }
}

internal sealed class UpdateOpeningLoanValidator : AbstractValidator<UpdateOpeningLoanCommand>
{
    public UpdateOpeningLoanValidator()
    {
        RuleFor(c => c.ProjectId).NotEmpty().WithMessage("المشروع مطلوب.");
        RuleFor(c => c.RegistrationDate).NotEmpty().WithMessage("تاريخ التسجيل مطلوب.");
        RuleFor(c => c.Notes).MaximumLength(1000);
        LoanInputRules.Guarantor(this, c => c.Guarantor);
        RuleFor(c => c.CollectedToDate).GreaterThanOrEqualTo(0).Must(LoanOpeningRules.HasTwoDecimals)
            .WithMessage("المحصَّل حتى الآن رقم موجب بخانتين عشريتين على الأكثر.");
        RuleFor(c => c.AsOfDate).NotEmpty().WithMessage("تاريخ «حتى» مطلوب.");
    }
}

/// <summary>R2-FIX-1 (I-1): the opening figures' checks - the as-of date not in the future (400 <c>Finance.FutureDate</c>)
/// and not before the execution date (400 <c>Loan.OpeningDateInvalid</c>); 0 ≤ collected &lt; NetDue (400
/// <c>Loan.OpeningAmountInvalid</c>).</summary>
internal static class LoanOpeningRules
{
    public static bool HasTwoDecimals(decimal value) => decimal.Round(value, 2) == value;

    public static Result Check(TimeProvider timeProvider, DateOnly executionDate, decimal netDue, decimal collectedToDate, DateOnly asOfDate)
    {
        if (asOfDate > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure(FinanceErrors.FutureDate);
        }

        if (asOfDate < executionDate)
        {
            return Result.Failure(LoanErrors.OpeningDateInvalid);
        }

        return collectedToDate < 0 || collectedToDate >= netDue ? Result.Failure(LoanErrors.OpeningAmountInvalid) : Result.Success();
    }
}

/// <summary>
/// Finance.Loans.Setup. R2-FIX-1 (I-1) «قرض قائم»: a loan that existed before go-live is entered once - the register's
/// checks (borrower, product, project, dates, the concurrent rule D-R2-6), then the opening figures. It is created in
/// AwaitingApproval («مسودة») and «تفعيل» makes it Active, with <c>IsOpeningBalance</c>, the schedule from the
/// execution date and the collected-so-far laid oldest first as opening allocations. No document and no ledger row: the
/// loan fund's cash already reflects the past payout and collections. From then on its collections are normal documents.
/// </summary>
internal sealed class RegisterOpeningLoanHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider, IFamilyDirectory beneficiaries)
    : ICommandHandler<RegisterOpeningLoanCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(RegisterOpeningLoanCommand command, CancellationToken ct = default)
    {
        Result<LoanRegistration> prepared = await LoanRegistration.PrepareAsync(db, fundContext, timeProvider, beneficiaries, command.ToRegister(), ct);
        if (prepared.IsFailure)
        {
            return Result.Failure<Guid>(prepared.Error);
        }

        LoanRegistration r = prepared.Value!;
        Result opening = LoanOpeningRules.Check(timeProvider, r.ExecutionDate, r.Product.NetDue, command.CollectedToDate, command.AsOfDate);
        if (opening.IsFailure)
        {
            return Result.Failure<Guid>(opening.Error);
        }

        string number = await DocumentNumbering.NextAsync(db, "ln", "LN", ct);
        Result<Loan> loanResult = Loan.RegisterOpening(
            number, r.BorrowerId, r.Product, command.ProjectId, r.FundId, command.RegistrationDate, command.ExecutionDateOverride, r.ExecutionDate,
            command.Guarantor?.Name.Trim(), command.Guarantor?.NationalId, command.Guarantor?.Phone?.Trim(), command.Notes?.Trim(), r.Concurrent,
            command.CollectedToDate, command.AsOfDate, Guid.Parse(currentUser.UserId!));
        if (loanResult.IsFailure)
        {
            return loanResult.Error;
        }

        Loan loan = loanResult.Value!;
        r.Product.Lock();
        db.Add(loan);
        LoanLedger.LayOpening(db, new LoanState(loan, [], []), timeProvider.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        return Result.Success(loan.Id);
    }
}

/// <summary>
/// Finance.Loans.Setup. R2-FIX-1 (I-1): an opening loan's figures (project, dates, guarantor, notes, collected-so-far,
/// as-of) are edited only while no document collection and no write-off touch it (409 <c>Loan.OpeningLocked</c>, read
/// after the loan lock). The schedule and the opening allocations are removed and laid again (the BR-007 exception of
/// <see cref="LoanLedger.ClearOpeningAsync"/>). Any other loan → 409 <c>Loan.InvalidTransition</c>.
/// </summary>
internal sealed class UpdateOpeningLoanHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider)
    : ICommandHandler<UpdateOpeningLoanCommand>
{
    public async Task<Result> HandleAsync(UpdateOpeningLoanCommand command, CancellationToken ct = default)
    {
        LoanState? state = await LoanLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure(LoanErrors.NotFound);
        }

        Loan loan = state.Loan;
        if (!loan.IsOpeningBalance || loan.Status is not (LoanStatus.Active or LoanStatus.AwaitingApproval))
        {
            return Result.Failure(LoanErrors.InvalidTransition);
        }

        if (await LoanLedger.OpeningLockedAsync(db, fundContext, loan.Id, ct))
        {
            return Result.Failure(LoanErrors.OpeningLocked);
        }

        if (command.RegistrationDate > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure(FinanceErrors.FutureDate);
        }

        if (loan.ProjectId != command.ProjectId)
        {
            Result project = await LoanRules.ActiveProjectAsync(db, command.ProjectId, ct);
            if (project.IsFailure)
            {
                return project;
            }
        }

        DateOnly execution = await LoanRules.ExecutionDateAsync(db, command.RegistrationDate, command.ExecutionDateOverride, ct);
        Result opening = LoanOpeningRules.Check(timeProvider, execution, loan.NetDue, command.CollectedToDate, command.AsOfDate);
        if (opening.IsFailure)
        {
            return opening;
        }

        // Remove first (one save), then lay again - the (LoanId, SeqNo) unique index never sees both schedules.
        await LoanLedger.ClearOpeningAsync(db, fundContext, state, ct);
        await db.SaveChangesAsync(ct);
        Result updateResult2 = loan.Update(command.ProjectId, command.RegistrationDate, command.ExecutionDateOverride, execution,
            command.Guarantor?.Name.Trim(), command.Guarantor?.NationalId, command.Guarantor?.Phone?.Trim(), command.Notes?.Trim());
        if (updateResult2.IsFailure)
        {
            return updateResult2.Error;
        }

        Result setOpeningResult = loan.SetOpening(command.CollectedToDate, command.AsOfDate);
        if (setOpeningResult.IsFailure)
        {
            return setOpeningResult.Error;
        }

        LoanLedger.LayOpening(db, state, timeProvider.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Loans.Manage. Draft or AwaitingApproval only, never an opening loan (409 <c>Loan.InvalidTransition</c>): project, dates,
/// guarantor and notes. The product never changes. The execution date is recomputed from the new dates.</summary>
internal sealed class UpdateLoanHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider) : ICommandHandler<UpdateLoanCommand>
{
    public async Task<Result> HandleAsync(UpdateLoanCommand command, CancellationToken ct = default)
    {
        Loan? loan = await db.Loans.ApplyFundScope(fundContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (loan is null)
        {
            return Result.Failure(LoanErrors.NotFound);
        }

        // R2-FIX-1: an opening loan's dates carry its laid schedule - it is edited through PUT /loans/{id}/opening only.
        if (!loan.IsEditable || loan.IsOpeningBalance)
        {
            return Result.Failure(LoanErrors.InvalidTransition);
        }

        if (command.RegistrationDate > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure(FinanceErrors.FutureDate);
        }

        if (loan.ProjectId != command.ProjectId)
        {
            Result project = await LoanRules.ActiveProjectAsync(db, command.ProjectId, ct);
            if (project.IsFailure)
            {
                return project;
            }
        }

        DateOnly execution = await LoanRules.ExecutionDateAsync(db, command.RegistrationDate, command.ExecutionDateOverride, ct);
        Result updateResult = loan.Update(command.ProjectId, command.RegistrationDate, command.ExecutionDateOverride, execution,
            command.Guarantor?.Name.Trim(), command.Guarantor?.NationalId, command.Guarantor?.Phone?.Trim(), command.Notes?.Trim());
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Loans.Manage or Setup. «تفعيل»: AwaitingApproval → Draft (an opening loan → Active), one step by whoever
/// may manage loans (approvals removed, 2026-12-10). The loan row is locked first.</summary>
internal sealed class ApproveConcurrentLoanHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ApproveConcurrentLoanCommand>
{
    public async Task<Result> HandleAsync(ApproveConcurrentLoanCommand command, CancellationToken ct = default)
    {
        LoanState? state = await LoanLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure(LoanErrors.NotFound);
        }

        if (state.Loan.Status != LoanStatus.AwaitingApproval)
        {
            return Result.Failure(LoanErrors.InvalidTransition);
        }

        var approver = Guid.Parse(currentUser.UserId!);
        Result approveConcurrentResult = state.Loan.ApproveConcurrent(approver, timeProvider.GetUtcNow().UtcDateTime);
        if (approveConcurrentResult.IsFailure)
        {
            return approveConcurrentResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>
/// Finance.Loans.Manage. D-R2-5: Draft, AwaitingApproval or PayoutPending → Cancelled. An opening loan (R2-FIX-1): Active
/// or AwaitingApproval → Cancelled while no document touches it (409 <c>Loan.OpeningLocked</c> otherwise). A PayoutPending loan's waiting
/// payout document is cancelled in the same transaction. Lock order: the payout document first, then the loan (the order
/// of <c>TransactionApproval</c>), so a cancel and an approval of the same payout can never wait on each other in reverse.
/// </summary>
internal sealed class CancelLoanHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CancelLoanCommand>
{
    public async Task<Result> HandleAsync(CancelLoanCommand command, CancellationToken ct = default)
    {
        Guid? payoutId = await db.Loans.ApplyFundScope(fundContext).Where(l => l.Id == command.Id).Select(l => l.PayoutTransactionId).FirstOrDefaultAsync(ct);
        if (payoutId is Guid documentId)
        {
            await TransactionLock.LockAsync(db, documentId, ct);
        }

        LoanState? state = await LoanLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure(LoanErrors.NotFound);
        }

        Loan loan = state.Loan;
        string reason = command.Reason.Trim();
        if (loan.IsOpeningBalance)
        {
            // R2-FIX-1 (I-1, B1): an opening loan - Active, or AwaitingApproval (this is also its rejection) - is cancelled
            // only while no document collection and no write-off touch it; its schedule and opening allocations go.
            if (loan.Status is not (LoanStatus.Active or LoanStatus.AwaitingApproval))
            {
                return Result.Failure(LoanErrors.InvalidTransition);
            }

            if (await LoanLedger.OpeningLockedAsync(db, fundContext, loan.Id, ct))
            {
                return Result.Failure(LoanErrors.OpeningLocked);
            }

            await LoanLedger.ClearOpeningAsync(db, fundContext, state, ct);
            Result cancelOpeningResult = loan.CancelOpening(reason);
            if (cancelOpeningResult.IsFailure)
            {
                return cancelOpeningResult.Error;
            }

            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        if (loan.Status is not (LoanStatus.Draft or LoanStatus.AwaitingApproval or LoanStatus.PayoutPending) || loan.PayoutTransactionId != payoutId)
        {
            return Result.Failure(LoanErrors.InvalidTransition);
        }

        var caller = Guid.Parse(currentUser.UserId!);
        if (loan.PayoutTransactionId is Guid docId)
        {
            FinancialTransaction doc = await db.FinancialTransactions.FirstAsync(t => t.Id == docId, ct);
            if (doc.Status is not (TransactionStatus.Draft or TransactionStatus.PendingApproval))
            {
                return Result.Failure(LoanErrors.InvalidTransition);
            }

            Result cancelResult2 = doc.Cancel(caller, timeProvider.GetUtcNow().UtcDateTime, reason);
            if (cancelResult2.IsFailure)
            {
                return cancelResult2.Error;
            }

        }

        Result cancelResult = loan.Cancel(reason);
        if (cancelResult.IsFailure)
        {
            return cancelResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>
/// Finance.Loans.Manage. §3.1 Payout: the loan must be Draft (AwaitingApproval → 409 <c>Loan.NeedsManagerApproval</c>,
/// anything else 409 <c>Loan.NotPayable</c>); the account must be an active loan-fund account in scope (409
/// <c>Loan.AccountNotInLoanFund</c>). An Expense of the full amount (D-R2-1) is created - category «صرف
/// قرض حسن», payee = the borrower's name and national ID - after every v1 money rule and the submit balance reservation, and
/// posted at once. association_docs#154: with <c>AsDraft</c> it stays a Draft, without the reservation (its posting checks the
/// balance), and the loan waits in PayoutPending; its account may wait too, until the payout is posted.
/// </summary>
internal sealed class RequestLoanPayoutHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    ISupplierDirectory suppliers, IFamilyDirectory beneficiaries)
    : ICommandHandler<RequestLoanPayoutCommand, LoanDocumentResult>
{
    public async Task<Result<LoanDocumentResult>> HandleAsync(RequestLoanPayoutCommand command, CancellationToken ct = default)
    {
        LoanState? state = await LoanLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure<LoanDocumentResult>(LoanErrors.NotFound);
        }

        Loan loan = state.Loan;
        if (loan.Status != LoanStatus.Draft)
        {
            return Result.Failure<LoanDocumentResult>(loan.Status == LoanStatus.AwaitingApproval ? LoanErrors.NeedsManagerApproval : LoanErrors.NotPayable);
        }

        Result<LoanDocumentResult> created = await LoanDocuments.CreateAsync(
            db, fundContext, currentUser, timeProvider, new TransactionRefs(suppliers, beneficiaries), loan,
            TransactionType.Expense, command.Date, loan.Amount, command.AccountId, command.PaymentMethod, command.Reference, notes: null, ct,
            asDraft: command.AsDraft);
        if (created.IsFailure)
        {
            return created;
        }

        Result requestPayoutResult = loan.RequestPayout(created.Value!.TransactionId);
        if (requestPayoutResult.IsFailure)
        {
            return requestPayoutResult.Error;
        }

        await db.SaveChangesAsync(ct);
        if (command.AsDraft)
        {
            return created;
        }

        // Approvals removed (2026-12-10): the payout posts at once - the loan is PayoutPending with this document, so
        // TransactionApproval's loan check passes and the loan becomes Active in the same transaction.
        Result posted = await LoanDocuments.PostAsync(db, fundContext, currentUser, timeProvider, created.Value!.TransactionId, beneficiaries, ct);
        return posted.IsFailure ? Result.Failure<LoanDocumentResult>(posted.Error) : created;
    }
}

/// <summary>
/// Finance.Loans.Manage. association_docs#154: posts the Draft payout a PayoutPending loan waits for, through the one «ترحيل» path
/// (<see cref="TransactionSubmit"/>): every rule and the balance again, then the loan is Active. <c>AccountId</c> is set on it first; a
/// payout that has none and gets none → 409 <c>Finance.AccountRequired</c>. A loan with nothing waiting →
/// 409 <c>Loan.NotPayable</c>. Lock order: the document first, then the loan (as in <see cref="CancelLoanHandler"/>); the
/// posting takes the party keys and the accounts. A refusal rolls back, so the loan and the Draft stay as they were.
/// </summary>
internal sealed class PostLoanPayoutHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    ISupplierDirectory suppliers, IFamilyDirectory beneficiaries)
    : ICommandHandler<PostLoanPayoutCommand, LoanDocumentResult>
{
    public async Task<Result<LoanDocumentResult>> HandleAsync(PostLoanPayoutCommand command, CancellationToken ct = default)
    {
        Guid? payoutId = await db.Loans.ApplyFundScope(fundContext).Where(l => l.Id == command.Id).Select(l => l.PayoutTransactionId).FirstOrDefaultAsync(ct);
        if (payoutId is Guid documentId)
        {
            await TransactionLock.LockAsync(db, documentId, ct);
        }

        LoanState? state = await LoanLedger.LockAsync(db, fundContext, command.Id, ct);
        if (state is null)
        {
            return Result.Failure<LoanDocumentResult>(LoanErrors.NotFound);
        }

        // Read again under the locks: posted, discarded or cancelled meanwhile, or another document waits now.
        if (state.Loan.Status != LoanStatus.PayoutPending || payoutId is null || state.Loan.PayoutTransactionId != payoutId)
        {
            return Result.Failure<LoanDocumentResult>(LoanErrors.NotPayable);
        }

        FinancialTransaction doc = await db.FinancialTransactions.ApplyFundScope(fundContext).FirstAsync(t => t.Id == payoutId, ct);
        if (command.AccountId is Guid accountId)
        {
            Result account = await LoanDocuments.CheckAccountAsync(db, fundContext, accountId, doc.FundId, ct);
            Result assigned = account.IsFailure ? account : doc.AssignAccount(accountId);
            if (assigned.IsFailure)
            {
                return Result.Failure<LoanDocumentResult>(assigned.Error);
            }
        }

        Result posted = await TransactionSubmit.SubmitAndPostAsync(
            db, fundContext, timeProvider, suppliers, beneficiaries, doc, Guid.Parse(currentUser.UserId!), ct);
        if (posted.IsFailure)
        {
            return Result.Failure<LoanDocumentResult>(posted.Error);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(new LoanDocumentResult(doc.Id, doc.Number));
    }
}

/// <summary>The loan's money documents - a payout Expense or a collection Income - created (then posted by the caller) after every v1
/// money rule (TransactionRules with the system category allowed), the account in the loan's fund, and (an Expense) the
/// submit balance reservation. The creator is the recorder. A Draft payout (association_docs#154) is neither submitted nor
/// checked against the balance here: its posting does both.</summary>
internal static class LoanDocuments
{
    public static async Task<Result<LoanDocumentResult>> CreateAsync(
        FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider, TransactionRefs refs, Loan loan,
        TransactionType type, DateOnly? date, decimal amount, Guid? accountId, string? paymentMethod, string? reference, string? notes,
        CancellationToken ct, bool needsReview = false, bool asDraft = false)
    {
        if (accountId is null && !asDraft)
        {
            return Result.Failure<LoanDocumentResult>(TransactionErrors.AccountRequired);
        }

        Result account = await CheckAccountAsync(db, fundContext, accountId, loan.FundId, ct);
        if (account.IsFailure)
        {
            return Result.Failure<LoanDocumentResult>(account.Error);
        }

        string code = type == TransactionType.Expense ? TransactionCategory.SystemCodes.LoanPayout : TransactionCategory.SystemCodes.LoanRepayment;
        Guid categoryId = await db.TransactionCategories.Where(c => c.Code == code).Select(c => c.Id).FirstAsync(ct);
        DateOnly day = date ?? OrganizationCalendar.Today(timeProvider);
        PaymentMethod? method = TransactionInput.Method(paymentMethod);
        Result<DocumentPlace> checkd = await TransactionRules.CheckDraftAsync(
            db, fundContext, timeProvider, refs, type, day, accountId, waitingFundId: loan.FundId, categoryId, method, null, null, null,
            allowReservedCategory: true, ct);
        if (checkd.IsFailure)
        {
            return Result.Failure<LoanDocumentResult>(checkd.Error);
        }

        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, loan.FundId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<LoanDocumentResult>(scope.Error);
        }

        if (type == TransactionType.Expense && !asDraft && accountId is Guid payingId)
        {
            decimal balance = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext).Where(a => a.Id == payingId).Select(a => a.Balance).FirstAsync(ct);
            decimal reserved = await TransactionRules.PendingOutflowAsync(db, payingId, Guid.Empty, ct);
            if (amount > balance - reserved)
            {
                return Result.Failure<LoanDocumentResult>(FinanceErrors.InsufficientBalance);
            }
        }

        var party = await db.Borrowers.Where(b => b.Id == loan.BorrowerId).Select(b => new { b.FullName, b.NationalId }).FirstAsync(ct);
        string partyText = $"{party.FullName} - {party.NationalId}";
        var recorder = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        FinancialTransaction doc;
        if (type == TransactionType.Expense)
        {
            string number = await DocumentNumbering.NextAsync(db, "exp", "EXP", ct);
            Result<FinancialTransaction> created = FinancialTransaction.NewExpense(
                number, day, amount, accountId, loan.FundId, checkd.Value!.FundKind, categoryId, method, null, null, partyText,
                reference ?? loan.Number, notes, recorder, TransactionSource.Loans, loanId: loan.Id);
            if (created.IsFailure)
            {
                return created.Error;
            }

            doc = created.Value!;
        }
        else
        {
            string number = await DocumentNumbering.NextAsync(db, "inc", "INC", ct);
            Result<FinancialTransaction> created = FinancialTransaction.NewIncome(
                number, day, amount, accountId, loan.FundId, checkd.Value!.FundKind, categoryId, method, null, partyText,
                reference ?? loan.Number, notes, recorder, TransactionSource.Loans, loanId: loan.Id);
            if (created.IsFailure)
            {
                return created.Error;
            }

            doc = created.Value!;
        }

        if (needsReview)
        {
            Result flagNeedsReviewResult = doc.FlagNeedsReview(LoanCollectionRules.ReviewReason);
            if (flagNeedsReviewResult.IsFailure)
            {
                return flagNeedsReviewResult.Error;
            }

        }

        if (!asDraft)
        {
            Result submitResult = doc.Submit(recorder, now);
            if (submitResult.IsFailure)
            {
                return submitResult.Error;
            }
        }

        db.FinancialTransactions.Add(doc);
        return Result.Success(new LoanDocumentResult(doc.Id, doc.Number));
    }

    /// <summary>association_docs#154: an edit of a loan's Draft document keeps what the loan set. Another amount or party → 409
    /// <c>Loan.InvalidTransition</c>, another category → 409 <c>Finance.CategoryMismatch</c>, an account of another fund → 409
    /// <c>Loan.AccountNotInLoanFund</c>. Any other document passes.</summary>
    public static async Task<Result> CheckEditAsync(
        FinanceDbContext db, IFundContext fundContext, FinancialTransaction doc, UpdateTransactionCommand command, CancellationToken ct)
    {
        if (doc.LoanId is null)
        {
            return Result.Success();
        }

        if (command.Amount != doc.Amount || command.PayeeSupplierId != doc.PayeeSupplierId || command.PayeeFamilyId != doc.PayeeFamilyId
            || command.PayeeText?.Trim() != doc.PayeeText?.Trim())
        {
            return Result.Failure(LoanErrors.InvalidTransition);
        }

        if (command.CategoryId != doc.CategoryId)
        {
            return Result.Failure(TransactionErrors.CategoryMismatch);
        }

        return await CheckAccountAsync(db, fundContext, command.AccountId, doc.FundId, ct);
    }

    /// <summary>A loan's money moves in its own fund only: another fund's account → 409 <c>Loan.AccountNotInLoanFund</c>. A Draft payout
    /// may have no account yet.</summary>
    public static async Task<Result> CheckAccountAsync(FinanceDbContext db, IFundContext fundContext, Guid? accountId, Guid loanFundId, CancellationToken ct)
    {
        if (accountId is not Guid id)
        {
            return Result.Success();
        }

        Result<ResolvedAccount> account = await TransactionRules.ResolveAccountAsync(db, fundContext, id, ct);
        if (account.IsFailure)
        {
            return account;
        }

        return account.Value!.FundId == loanFundId ? Result.Success() : Result.Failure(LoanErrors.AccountNotInLoanFund);
    }

    /// <summary>Posts a loan document the caller just created and saved (approvals removed, 2026-12-10): the one posting path,
    /// <c>TransactionApproval</c>, with the owned document (no second document lock), then save.</summary>
    public static async Task<Result> PostAsync(
        FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider, Guid transactionId,
        IFamilyDirectory families, CancellationToken ct)
    {
        FinancialTransaction doc = db.FinancialTransactions.Local.First(t => t.Id == transactionId);
        Result inScope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, doc.FundId, ct);
        if (inScope.IsFailure)
        {
            return inScope;
        }

        Result<FinancialTransaction> posted = await TransactionApproval.ApproveAsync(
            db, fundContext, doc.Id, Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime, ct, ownedDocument: doc, families: families);
        if (posted.IsFailure)
        {
            return posted;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
