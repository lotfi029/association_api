using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Loans;
using Finance.Domain.Contacts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Loans;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Loans;

/// <summary>
/// Rev. 2 §3.2 / SR-5.11: the collection checks shared by the preview, the create and the review, in the sheet's order:
/// <list type="number">
/// <item>the loan must be Active (409 <c>Loan.NotActive</c>; a payout not approved yet → <c>Loan.NotPaidOut</c>);</item>
/// <item>the date is required and not in the future (400 <c>Finance.FutureDate</c>);</item>
/// <item>R2-FIX-2 (F-2): an opening loan's collection is not dated before its <c>OpeningAsOfDate</c> (400
/// <c>Loan.CollectionBeforeOpening</c>; the approval re-checks it through <see cref="BeforeOpening"/>);</item>
/// <item>the amount is positive and not above the remaining balance less the pending collections (409 <c>Loan.Overpaid</c>,
/// the remaining in <c>detail</c>);</item>
/// <item>the account is in the loan fund (409 <c>Loan.AccountNotInLoanFund</c>, at create);</item>
/// <item>|amount − the scheduled installment| &gt; 0.50 → a warning, saved with NeedsReview «المبلغ يختلف عن القسط».</item>
/// </list>
/// </summary>
internal static class LoanCollectionRules
{
    /// <summary>D-R2-13: the review reason of a collection that differs from the installment by more than 0.50 - the
    /// sheet's «المبلغ يختلف عن القسط». The review endpoint clears only this reason.</summary>
    public const string ReviewReason = "المبلغ يختلف عن القسط";

    /// <summary>R2-FIX-2 (F-2): the one before-opening rule of the preview, the create and the approval - a collection of an
    /// opening loan dated before its <c>OpeningAsOfDate</c> (the collected-so-far already covers that period).</summary>
    public static Error? BeforeOpening(Loan loan, DateOnly date) =>
        loan.IsOpeningBalance && loan.OpeningAsOfDate is DateOnly asOf && date < asOf ? LoanErrors.CollectionBeforeOpening(asOf) : null;

    public static async Task<Result<LoanCollectionPreview>> PreviewAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, Guid loanId, decimal amount, DateOnly? date, CancellationToken ct)
    {
        (DateOnly today, int grace) = await LoanReadModel.ClockAsync(db, timeProvider, ct);
        IReadOnlyList<LoanRead> read = await LoanReadModel.LoadAsync(db, fundContext, db.Loans.ApplyFundScope(fundContext).Where(l => l.Id == loanId), today, grace, ct);
        if (read.Count == 0)
        {
            return Result.Failure<LoanCollectionPreview>(LoanErrors.NotFound);
        }

        LoanRead r = read[0];
        decimal pending = await LoanLedger.PendingCollectionsAsync(db, fundContext, loanId, null, ct);
        int q = r.Figures.PaidCount;
        // The scheduled installment is installment Q + 1's full amount - N, or Last on the final one (§3.2 rule 5).
        decimal scheduled = q < r.Rows.Count ? r.Rows[q].Amount : r.Loan.InstallmentAmount;

        decimal available = Math.Max(0m, r.Figures.Remaining - pending);
        CoverageResult coverage = LoanMath.Coverage(r.Rows, Math.Min(Math.Max(amount, 0m), available), r.Figures.Remaining);
        string check = r.Loan.Status switch
        {
            LoanStatus.Draft or LoanStatus.AwaitingApproval or LoanStatus.PayoutPending => LoanErrors.NotPaidOut.Code,
            not LoanStatus.Active => LoanErrors.NotActive.Code,
            _ when date is DateOnly d && d > today => FinanceErrors.FutureDate.Code,
            _ when date is DateOnly d && BeforeOpening(r.Loan, d) is Error before => before.Code,
            _ when amount <= 0 || amount > available => "Loan.Overpaid",
            _ when Math.Abs(amount - scheduled) > LoanMath.ReviewTolerance => "AmountDiffers",
            _ => "Ok",
        };

        return Result.Success(new LoanCollectionPreview(
            scheduled, q + 1, [.. coverage.Lines.Select(l => new CoverageLineItem(l.SeqNo, l.Applied, l.Completes, l.PaidBefore))], LoanMath.CoverageSentence(coverage.Lines),
            coverage.InstallmentsLeftAfter, r.Figures.Remaining, pending, coverage.RemainingAfter, check));
    }
}

internal sealed class PreviewLoanCollectionHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider)
    : IQueryHandler<PreviewLoanCollectionQuery, LoanCollectionPreview>
{
    public Task<Result<LoanCollectionPreview>> HandleAsync(PreviewLoanCollectionQuery query, CancellationToken ct = default) =>
        LoanCollectionRules.PreviewAsync(db, fundContext, timeProvider, query.Id, query.Amount, query.Date, ct);
}

internal sealed class RecordLoanCollectionValidator : AbstractValidator<RecordLoanCollectionCommand>
{
    public RecordLoanCollectionValidator()
    {
        RuleFor(c => c.Date).NotEmpty().WithMessage("أدخل التاريخ.");
        TransactionInput.Amount(this, c => c.Amount);
        RuleFor(c => c.AccountId).NotEmpty().WithMessage("اختر الخزينة أو الحساب.");
        RuleFor(c => c.PaymentMethod).Must(TransactionInput.MethodIsValid).WithMessage("طريقة الدفع يجب أن تكون Cash أو BankTransfer أو Cheque أو Card أو MobileWallet.");
        RuleFor(c => c.Notes).MaximumLength(1000);
    }
}

/// <summary>
/// Finance.Loans.Collect. §3.2 Create: the sheet's checks in order, then an Income created and posted at once (the creator is
/// the recorder; approvals removed 2026-12-10) - category «سداد قرض حسن», source = the borrower - flagged NeedsReview when the amount differs from the
/// installment (D-R2-13). The overpay check here is the early warning (pending collections counted, unlocked); the
/// approval re-checks it under the loan lock and is the definitive one (D-17).
/// </summary>
internal sealed class RecordLoanCollectionHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    ISupplierDirectory suppliers, IFamilyDirectory beneficiaries)
    : ICommandHandler<RecordLoanCollectionCommand, LoanCollectionResult>
{
    public async Task<Result<LoanCollectionResult>> HandleAsync(RecordLoanCollectionCommand command, CancellationToken ct = default)
    {
        // Approvals removed (2026-12-10): the collection posts in this request, so the loan is locked before any read of it
        // (the preview, the tracked loan) - the reads below see what concurrent collections committed.
        await LoanLedger.LockAsync(db, fundContext, command.Id, ct);
        Result<LoanCollectionPreview> preview = await LoanCollectionRules.PreviewAsync(db, fundContext, timeProvider, command.Id, command.Amount, command.Date, ct);
        if (preview.IsFailure)
        {
            return Result.Failure<LoanCollectionResult>(preview.Error);
        }

        LoanCollectionPreview p = preview.Value!;
        Loan loan = await db.Loans.ApplyFundScope(fundContext).FirstAsync(l => l.Id == command.Id, ct);
        Error? blocked = p.Check switch
        {
            "Loan.NotPaidOut" => LoanErrors.NotPaidOut,
            "Loan.NotActive" => LoanErrors.NotActive,
            "Finance.FutureDate" => FinanceErrors.FutureDate,
            "Loan.CollectionBeforeOpening" => LoanCollectionRules.BeforeOpening(loan, command.Date),
            "Loan.Overpaid" => LoanErrors.Overpaid(Math.Max(0m, p.Remaining - p.PendingCollections)),
            _ => null,
        };
        if (blocked is not null)
        {
            return Result.Failure<LoanCollectionResult>(blocked);
        }

        bool review = p.Check == "AmountDiffers";
        Result<LoanDocumentResult> created = await LoanDocuments.CreateAsync(
            db, fundContext, currentUser, timeProvider, new TransactionRefs(suppliers, beneficiaries), loan,
            TransactionType.Income, command.Date, command.Amount, command.AccountId, command.PaymentMethod, reference: null, command.Notes, ct,
            needsReview: review);
        if (created.IsFailure)
        {
            return Result.Failure<LoanCollectionResult>(created.Error);
        }

        await db.SaveChangesAsync(ct);
        Result posted = await LoanDocuments.PostAsync(db, fundContext, currentUser, timeProvider, created.Value!.TransactionId, beneficiaries, ct);
        if (posted.IsFailure)
        {
            return Result.Failure<LoanCollectionResult>(posted.Error);
        }

        return Result.Success(new LoanCollectionResult(created.Value!.TransactionId, created.Value!.Number, review, p));
    }
}

/// <summary>Finance.Loans.Manage. D-R2-13 «تمت المراجعة»: clears the review flag of a loan collection - only the loan's
/// own reason; any other document → 409 <c>Loan.NotCollection</c>. Idempotent.</summary>
internal sealed class ReviewLoanCollectionHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<ReviewLoanCollectionCommand>
{
    public async Task<Result> HandleAsync(ReviewLoanCollectionCommand command, CancellationToken ct = default)
    {
        await TransactionLock.LockAsync(db, command.TransactionId, ct);
        FinancialTransaction? doc = await db.FinancialTransactions.ApplyFundScope(fundContext).FirstOrDefaultAsync(t => t.Id == command.TransactionId, ct);
        if (doc is null)
        {
            return Result.Failure(TransactionErrors.NotFound);
        }

        if (doc.LoanId is null || doc.Type != TransactionType.Income)
        {
            return Result.Failure(LoanErrors.NotCollection);
        }

        if (!doc.NeedsReview)
        {
            return Result.Success();
        }

        if (doc.NeedsReviewReason != ReviewReasonText)
        {
            return Result.Failure(LoanErrors.NotCollection);
        }

        doc.ClearNeedsReview();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private const string ReviewReasonText = LoanCollectionRules.ReviewReason;
}

internal sealed class AddLoanContactValidator : AbstractValidator<AddLoanContactCommand>
{
    public AddLoanContactValidator()
    {
        RuleFor(c => c.Reason).Must(r => EnumInput.TryParseDefined(r, out ContactReason _)).WithMessage("سبب التواصل غير معروف.");
        RuleFor(c => c.Outcome).Must(o => EnumInput.TryParseDefined(o, out ContactOutcome _)).WithMessage("نتيجة التواصل غير معروفة.");
        RuleFor(c => c.Note).MaximumLength(500);
    }
}

/// <summary>Finance.Loans.Collect. SR-5.14: one contact with the borrower, insert-only (no update or delete route).</summary>
internal sealed class AddLoanContactHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<AddLoanContactCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddLoanContactCommand command, CancellationToken ct = default)
    {
        Guid? borrowerId = await db.Loans.ApplyFundScope(fundContext).Where(l => l.Id == command.Id).Select(l => (Guid?)l.BorrowerId).FirstOrDefaultAsync(ct);
        if (borrowerId is not Guid borrower)
        {
            return Result.Failure<Guid>(LoanErrors.NotFound);
        }

        EnumInput.TryParseDefined(command.Reason, out ContactReason reason);
        EnumInput.TryParseDefined(command.Outcome, out ContactOutcome outcome);
        var contact = ContactLog.ForLoan(borrower, command.Id, reason, outcome, command.FollowUpOn, command.Note?.Trim(),
            Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
        db.Add(contact);
        await db.SaveChangesAsync(ct);
        return Result.Success(contact.Id);
    }
}

internal sealed class GetLoanContactsHandler(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees)
    : IQueryHandler<GetLoanContactsQuery, IReadOnlyList<LoanContactItem>>
{
    public async Task<Result<IReadOnlyList<LoanContactItem>>> HandleAsync(GetLoanContactsQuery query, CancellationToken ct = default)
    {
        if (!await db.Loans.ApplyFundScope(fundContext).AnyAsync(l => l.Id == query.Id, ct))
        {
            return Result.Failure<IReadOnlyList<LoanContactItem>>(LoanErrors.NotFound);
        }

        return Result.Success(await LoanContactReads.ListAsync(db, fundContext, employees, query.Id, ct));
    }
}
