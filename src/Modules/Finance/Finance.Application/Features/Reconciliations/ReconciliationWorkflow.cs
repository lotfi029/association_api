using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Reconciliations;
using Finance.Contracts.Transactions;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Reconciliations;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Reconciliations;

internal sealed class SubmitReconciliationValidator : AbstractValidator<SubmitReconciliationCommand>
{
    public SubmitReconciliationValidator() => RuleFor(c => c.Reason).MaximumLength(500).WithMessage("السبب طويل جدًا.");
}

/// <summary>
/// Finance.Reconciliation.Prepare - <c>POST /{id}/submit</c>, «ترحيل الجرد أو المطابقة» (NOAPP: no second approver). The order
/// (S1/S2, N3):
/// <list type="number">
/// <item>the reconciliation row <c>FOR UPDATE</c> (R2), then read in scope (404);</item>
/// <item>status Draft - or PendingApproval left from before the approval step was removed (409 otherwise);</item>
/// <item>the account's row lock (<see cref="MoneyLedgerEngine.LockAccountsAsync"/>) - always, even with no
/// difference, so a transaction posting on the same account is serialised against this one (S1);</item>
/// <item>a Draft: a cash count needs its count, a bank reconciliation its statement balance (409); the snapshot
/// (<see cref="ReconciliationSnapshot"/>) taken under the lock; a non-zero difference needs a reason (400
/// <c>ReasonRequired</c>). A waiting one: the figures re-computed; moved since its submit → 409 <c>SnapshotChanged</c>
/// (O7 - «إعادة إلى المسودة», then submit again);</item>
/// <item>a non-zero difference: an Adjustment (system, «تسوية فرق» in or out, dated the as-of date, created by the
/// preparer) posted through <see cref="TransactionApproval"/> as a document this command owns (N3: no document lock; the
/// account lock, the period lock and the conditional update all apply - a negative adjustment on a short account is 409
/// <c>InsufficientBalance</c>);</item>
/// <item>Approved - from here the period is locked (D-FIN-18).</item>
/// </list>
/// Every step runs in the command's one transaction; any failure rolls all of it back (S3).
/// </summary>
internal sealed class SubmitReconciliationHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<SubmitReconciliationCommand, ReconciliationApproved>
{
    public async Task<Result<ReconciliationApproved>> HandleAsync(SubmitReconciliationCommand command, CancellationToken ct = default)
    {
        Reconciliation? r = await ReconciliationLock.LockAndReadAsync(db, fundContext, command.Id, ct);
        if (r is null || (await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, r.FundId, ct)).IsFailure)
        {
            // F3 rule: a handler that writes a money document names its fund gate itself.
            return Result.Failure<ReconciliationApproved>(ReconciliationErrors.NotFound);
        }

        if (r.Status is not (ReconciliationStatus.Draft or ReconciliationStatus.PendingApproval))
        {
            return Result.Failure<ReconciliationApproved>(ReconciliationErrors.InvalidTransition);
        }

        var approver = Guid.Parse(currentUser.UserId!);
        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        await MoneyLedgerEngine.LockAccountsAsync(db, [r.AccountId], ct);
        ReconciliationFigures figures;
        if (r.Status == ReconciliationStatus.Draft)
        {
            if (r.Kind == ReconciliationKind.CashCount && r.CountedBalance is null)
            {
                return Result.Failure<ReconciliationApproved>(ReconciliationErrors.CountRequired);
            }

            if (r.Kind == ReconciliationKind.BankStatement && r.StatementBalance is null)
            {
                return Result.Failure<ReconciliationApproved>(ReconciliationErrors.StatementRequired);
            }

            figures = await ReconciliationSnapshot.ComputeAsync(db, r, ct);
            string? reason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();
            if (figures.Difference != 0m && reason is null)
            {
                return Result.Failure<ReconciliationApproved>(ReconciliationErrors.ReasonRequired);
            }

            Result setReasonResult = r.SetReason(reason);
            if (setReasonResult.IsFailure)
            {
                return Result.Failure<ReconciliationApproved>(setReasonResult.Error);
            }

            Result submitResult = r.Submit(figures.SystemBalance, figures.OutstandingIn, figures.OutstandingOut, figures.Difference!.Value, approver, nowUtc);
            if (submitResult.IsFailure)
            {
                return Result.Failure<ReconciliationApproved>(submitResult.Error);
            }
        }
        else
        {
            figures = await ReconciliationSnapshot.ComputeAsync(db, r, ct);
            if (figures.SystemBalance != r.SystemBalance || figures.OutstandingIn != r.OutstandingIn || figures.OutstandingOut != r.OutstandingOut
                || figures.Difference != r.Difference)
            {
                return Result.Failure<ReconciliationApproved>(ReconciliationErrors.SnapshotChanged);
            }
        }

        decimal difference = r.Difference!.Value;
        if (difference != 0m && string.IsNullOrWhiteSpace(r.Reason))
        {
            return Result.Failure<ReconciliationApproved>(ReconciliationErrors.ReasonRequired);
        }

        FinancialTransaction? adjustment = null;
        if (difference != 0m)
        {
            string code = difference > 0 ? TransactionCategory.SystemCodes.ReconciliationGain : TransactionCategory.SystemCodes.ReconciliationLoss;
            Guid categoryId = await db.TransactionCategories.Where(c => c.Code == code).Select(c => c.Id).FirstAsync(ct);
            Guid fundId = command.FundId ?? r.FundId;
            FundKind? fundKind = await db.Funds.ApplyFundScope(fundContext).Where(f => f.Id == fundId).Select(f => (FundKind?)f.Kind).FirstOrDefaultAsync(ct);
            if (fundKind is null)
            {
                return Result.Failure<ReconciliationApproved>(FinanceErrors.FundNotFound);
            }

            string number = await DocumentNumbering.NextAsync(db, "adj", "ADJ", ct);
            Result<FinancialTransaction> created = FinancialTransaction.NewAdjustment(
                number, r.AsOfDate, Math.Abs(difference), difference > 0 ? (short)1 : (short)-1, r.AccountId, fundId, fundKind.Value, categoryId,
                r.Id, $"{r.Number}: {r.Reason}", r.SubmittedBy ?? r.PreparedBy, nowUtc);
            if (created.IsFailure)
            {
                return Result.Failure<ReconciliationApproved>(created.Error);
            }

            adjustment = created.Value!;
            db.FinancialTransactions.Add(adjustment);

            Result<FinancialTransaction> approved = await TransactionApproval.ApproveAsync(
                db, fundContext, adjustment.Id, approver, nowUtc, ct, ownedDocument: adjustment, consent: new FundConsentBudget(command.Consent));
            if (approved.IsFailure)
            {
                return Result.Failure<ReconciliationApproved>(approved.Error);
            }

            // RV5 (FIN-F1): a bank adjustment matches no line on any bank statement, so nobody ever ticks it - it
            // came back as "outstanding" in every later bank reconciliation and approving that difference again
            // drifted the books. It is cleared by THIS reconciliation (the same exemption the opening balance has).
            if (r.Kind == ReconciliationKind.BankStatement)
            {
                Guid adjustmentId = adjustment.Id;
                foreach (Guid ledgerId in db.ChangeTracker.Entries<MoneyLedgerEntry>()
                    .Where(e => e.Entity.TransactionId == adjustmentId && e.Entity.AccountId == r.AccountId)
                    .Select(e => e.Entity.Id)
                    .ToList())
                {
                    db.ReconciliationItems.Add(ReconciliationItem.Create(ledgerId, r.Id));
                }
            }
        }

        Result approveResult = r.Approve(adjustment?.Id, approver, nowUtc);
        if (approveResult.IsFailure)
        {
            return Result.Failure<ReconciliationApproved>(approveResult.Error);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(new ReconciliationApproved(r.Id, difference, adjustment?.Id, adjustment?.Number));
    }
}

/// <summary>Finance.Reconciliation.Prepare - <c>POST /{id}/return-to-draft</c>: PendingApproval → Draft, keeping the count,
/// the statement balance and the cleared items, so it can be corrected and submitted again. The way out of O7's
/// <c>SnapshotChanged</c>: a failed post rolls back entirely (S3), so the return is its own command.</summary>
internal sealed class ReturnReconciliationToDraftHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<ReturnReconciliationToDraftCommand>
{
    public async Task<Result> HandleAsync(ReturnReconciliationToDraftCommand command, CancellationToken ct = default)
    {
        Reconciliation? r = await ReconciliationLock.LockAndReadAsync(db, fundContext, command.Id, ct);
        if (r is null)
        {
            return Result.Failure(ReconciliationErrors.NotFound);
        }

        if (r.Status != ReconciliationStatus.PendingApproval)
        {
            return Result.Failure(ReconciliationErrors.InvalidTransition);
        }

        Result returnToDraftResult = r.ReturnToDraft();
        if (returnToDraftResult.IsFailure)
        {
            return returnToDraftResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CancelReconciliationValidator : AbstractValidator<CancelReconciliationCommand>
{
    public CancelReconciliationValidator() => RuleFor(c => c.Reason).MaximumLength(500).WithMessage("السبب طويل جدًا.");
}

/// <summary>Finance.Reconciliation.Prepare - <c>POST /{id}/cancel</c>: Draft or PendingApproval → Cancelled. O8: its cleared
/// items are deleted (they were never approved - a BR-007 exception like a Draft line), so those ledger rows can be cleared
/// by a later reconciliation. The count lines stay as the record of what was counted.</summary>
internal sealed class CancelReconciliationHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CancelReconciliationCommand>
{
    public async Task<Result> HandleAsync(CancelReconciliationCommand command, CancellationToken ct = default)
    {
        Reconciliation? r = await ReconciliationLock.LockAndReadAsync(db, fundContext, command.Id, ct);
        if (r is null)
        {
            return Result.Failure(ReconciliationErrors.NotFound);
        }

        if (r.Status is not (ReconciliationStatus.Draft or ReconciliationStatus.PendingApproval))
        {
            return Result.Failure(ReconciliationErrors.InvalidTransition);
        }

        await db.ReconciliationItems.Where(i => i.ReconciliationId == r.Id).ExecuteDeleteAsync(ct);
        Result cancelResult = r.Cancel(string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim(), Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
        if (cancelResult.IsFailure)
        {
            return cancelResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
