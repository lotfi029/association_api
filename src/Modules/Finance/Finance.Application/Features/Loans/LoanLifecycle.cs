using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Loans;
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
using Kitchen.Contracts;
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
        RuleFor(c => c.AccountId).NotEmpty().WithMessage("اختر الخزينة أو الحساب.");
        RuleFor(c => c.PaymentMethod).Must(TransactionInput.MethodIsValid).WithMessage("طريقة الدفع يجب أن تكون Cash أو BankTransfer أو Cheque أو Card أو MobileWallet.");
        RuleFor(c => c.Reference).MaximumLength(100);
    }
}

/// <summary>Shared registration checks: the loan fund, the active product and project, the execution date.</summary>
internal static class LoanRules
{
    /// <summary>D-R2-8: the one active loan fund (409 <c>Loan.FundMissing</c> if none).</summary>
    public static async Task<Result<Guid>> LoanFundAsync(FinanceDbContext db, CancellationToken ct)
    {
        Guid? fund = await db.Funds.Where(f => f.Kind == FundKind.Loan && f.IsActive).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);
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
internal sealed class RegisterLoanHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<RegisterLoanCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(RegisterLoanCommand command, CancellationToken ct = default)
    {
        if (command.RegistrationDate > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure<Guid>(FinanceErrors.FutureDate);
        }

        Result<Guid> fund = await LoanRules.LoanFundAsync(db, ct);
        if (fund.IsFailure)
        {
            return fund;
        }

        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fund.Value, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        LoanProduct? product = await db.LoanProducts.FirstOrDefaultAsync(p => p.Id == command.ProductId, ct);
        if (product is null)
        {
            return Result.Failure<Guid>(LoanErrors.ProductNotFound);
        }

        if (!product.IsActive)
        {
            return Result.Failure<Guid>(LoanErrors.ProductInactive);
        }

        Result project = await LoanRules.ActiveProjectAsync(db, command.ProjectId, ct);
        if (project.IsFailure)
        {
            return Result.Failure<Guid>(project.Error);
        }

        Guid borrowerId;
        bool concurrent = false;
        if (command.NewBorrower is NewBorrowerInput nb)
        {
            Result<Borrower> created = await BorrowerRules.CreateAsync(
                db, nb.FullName, nb.NationalId, nb.Phone, nb.CenterId, nb.VillageId, nb.BeneficiaryId, nb.Notes, ct);
            if (created.IsFailure)
            {
                return Result.Failure<Guid>(created.Error);
            }

            borrowerId = created.Value!.Id;
        }
        else
        {
            var borrower = await db.Borrowers.Where(b => b.Id == command.BorrowerId).Select(b => new { b.Id, b.IsActive }).FirstOrDefaultAsync(ct);
            if (borrower is null)
            {
                return Result.Failure<Guid>(LoanErrors.BorrowerNotFound);
            }

            if (!borrower.IsActive)
            {
                return Result.Failure<Guid>(LoanErrors.BorrowerInactive);
            }

            borrowerId = borrower.Id;
            concurrent = await LoanRules.HasOpenLoanAsync(db, fundContext, borrowerId, null, ct);
        }

        DateOnly execution = await LoanRules.ExecutionDateAsync(db, command.RegistrationDate, command.ExecutionDateOverride, ct);
        string number = await DocumentNumbering.NextAsync(db, "ln", "LN", ct);
        var loan = Loan.Register(
            number, borrowerId, product, command.ProjectId, fund.Value, command.RegistrationDate, command.ExecutionDateOverride, execution,
            command.Guarantor?.Name.Trim(), command.Guarantor?.NationalId, command.Guarantor?.Phone?.Trim(), command.Notes?.Trim(), concurrent,
            Guid.Parse(currentUser.UserId!));
        product.Lock();
        db.Loans.Add(loan);
        await db.SaveChangesAsync(ct);
        return Result.Success(loan.Id);
    }
}

/// <summary>Finance.Loans.Manage. Draft or AwaitingApproval only (409 <c>Loan.InvalidTransition</c>): project, dates,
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

        if (!loan.IsEditable)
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
        loan.Update(command.ProjectId, command.RegistrationDate, command.ExecutionDateOverride, execution,
            command.Guarantor?.Name.Trim(), command.Guarantor?.NationalId, command.Guarantor?.Phone?.Trim(), command.Notes?.Trim());
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Loans.Approve. D-R2-6: AwaitingApproval → Draft. With <c>Finance.RequireDifferentApprover</c> on, the
/// person who registered the loan cannot approve it (409 <c>Loan.SelfApproval</c>, A3). The loan row is locked first.</summary>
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
        if (state.Loan.CreatedBy == approver && await FinanceSettingsReader.GetBoolAsync(db, FinanceSettingKeys.RequireDifferentApprover, false, ct))
        {
            return Result.Failure(LoanErrors.SelfApproval);
        }

        state.Loan.ApproveConcurrent(approver, timeProvider.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>
/// Finance.Loans.Manage. D-R2-5: Draft, AwaitingApproval or PayoutPending → Cancelled. A PayoutPending loan's pending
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
        if (loan.Status is not (LoanStatus.Draft or LoanStatus.AwaitingApproval or LoanStatus.PayoutPending) || loan.PayoutTransactionId != payoutId)
        {
            return Result.Failure(LoanErrors.InvalidTransition);
        }

        string reason = command.Reason.Trim();
        var caller = Guid.Parse(currentUser.UserId!);
        if (loan.PayoutTransactionId is Guid docId)
        {
            FinancialTransaction doc = await db.FinancialTransactions.FirstAsync(t => t.Id == docId, ct);
            if (doc.Status != TransactionStatus.PendingApproval)
            {
                return Result.Failure(LoanErrors.InvalidTransition);
            }

            doc.Cancel(caller, timeProvider.GetUtcNow().UtcDateTime, reason);
        }

        loan.Cancel(reason);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>
/// Finance.Loans.Manage. §3.1 Payout: the loan must be Draft (AwaitingApproval → 409 <c>Loan.NeedsManagerApproval</c>,
/// anything else 409 <c>Loan.NotPayable</c>); the account must be an active loan-fund account in scope (409
/// <c>Loan.AccountNotInLoanFund</c>). An Expense of the full amount (D-R2-1) is created PendingApproval - category «صرف
/// قرض حسن», payee = the borrower's name and national ID - after every v1 money rule and the submit balance reservation.
/// </summary>
internal sealed class RequestLoanPayoutHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    ISupplierDirectory suppliers, IBeneficiaryDirectory beneficiaries, IKitchenDirectory kitchens, IKitchenSeasonReader seasons)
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
            db, fundContext, currentUser, timeProvider, new TransactionRefs(suppliers, beneficiaries, kitchens, seasons), loan,
            TransactionType.Expense, command.Date, loan.Amount, command.AccountId, command.PaymentMethod, command.Reference, notes: null, ct);
        if (created.IsFailure)
        {
            return created;
        }

        loan.RequestPayout(created.Value!.TransactionId);
        await db.SaveChangesAsync(ct);
        return created;
    }
}

/// <summary>The loan's money documents - a payout Expense or a collection Income - created PendingApproval after every v1
/// money rule (TransactionRules with the system category allowed), the account in the loan's fund, and (an Expense) the
/// submit balance reservation. The creator is the recorder.</summary>
internal static class LoanDocuments
{
    public static async Task<Result<LoanDocumentResult>> CreateAsync(
        FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider, TransactionRefs refs, Loan loan,
        TransactionType type, DateOnly? date, decimal amount, Guid accountId, string? paymentMethod, string? reference, string? notes,
        CancellationToken ct, bool needsReview = false)
    {
        Result<ResolvedAccount> account = await TransactionRules.ResolveAccountAsync(db, fundContext, accountId, ct);
        if (account.IsFailure)
        {
            return Result.Failure<LoanDocumentResult>(account.Error);
        }

        if (account.Value!.FundId != loan.FundId)
        {
            return Result.Failure<LoanDocumentResult>(LoanErrors.AccountNotInLoanFund);
        }

        string code = type == TransactionType.Expense ? TransactionCategory.SystemCodes.LoanPayout : TransactionCategory.SystemCodes.LoanRepayment;
        Guid categoryId = await db.TransactionCategories.Where(c => c.Code == code).Select(c => c.Id).FirstAsync(ct);
        DateOnly day = date ?? OrganizationCalendar.Today(timeProvider);
        PaymentMethod? method = TransactionInput.Method(paymentMethod);
        Result<ResolvedAccount> checkd = await TransactionRules.CheckIncomeOrExpenseAsync(
            db, fundContext, timeProvider, refs, type, day, accountId, categoryId, method, null, null, null, null, null,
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

        if (type == TransactionType.Expense)
        {
            decimal balance = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext).Where(a => a.Id == accountId).Select(a => a.Balance).FirstAsync(ct);
            decimal reserved = await TransactionRules.PendingOutflowAsync(db, accountId, Guid.Empty, ct);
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
            doc = FinancialTransaction.NewExpense(
                number, day, amount, accountId, loan.FundId, checkd.Value!.FundKind, categoryId, method, null, null, partyText,
                reference ?? loan.Number, notes, null, null, null, null, recorder, loanId: loan.Id);
        }
        else
        {
            string number = await DocumentNumbering.NextAsync(db, "inc", "INC", ct);
            doc = FinancialTransaction.NewIncome(
                number, day, amount, accountId, loan.FundId, checkd.Value!.FundKind, categoryId, method, null, partyText,
                reference ?? loan.Number, notes, null, null, null, recorder, loanId: loan.Id);
        }

        if (needsReview)
        {
            doc.FlagNeedsReview(LoanCollectionRules.ReviewReason);
        }

        doc.Submit(recorder, now);
        db.FinancialTransactions.Add(doc);
        return Result.Success(new LoanDocumentResult(doc.Id, doc.Number));
    }
}
