using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Reconciliations;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Reconciliations;
using Finance.Domain.Settings;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using Finance.Infrastructure.Settings;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Reconciliations;

internal sealed class SubmitReconciliationValidator : AbstractValidator<SubmitReconciliationCommand>
{
    public SubmitReconciliationValidator() => RuleFor(c => c.Reason).MaximumLength(500).WithMessage("السبب طويل جدًا.");
}

/// <summary>
/// Finance.Reconciliation.Prepare - <c>POST /{id}/submit</c>: Draft → PendingApproval with the snapshot
/// (<see cref="ReconciliationSnapshot"/>: system balance, outstanding in/out, difference). A cash count needs its count, a bank
/// reconciliation its statement balance (409). A non-zero difference needs a reason (400 <c>ReasonRequired</c>).
/// </summary>
internal sealed class SubmitReconciliationHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<SubmitReconciliationCommand>
{
    public async Task<Result> HandleAsync(SubmitReconciliationCommand command, CancellationToken ct = default)
    {
        Reconciliation? r = await ReconciliationLock.LockAndReadAsync(db, fundContext, command.Id, ct);
        if (r is null)
        {
            return Result.Failure(ReconciliationErrors.NotFound);
        }

        if (r.Status != ReconciliationStatus.Draft)
        {
            return Result.Failure(ReconciliationErrors.InvalidTransition);
        }

        if (r.Kind == ReconciliationKind.CashCount && r.CountedBalance is null)
        {
            return Result.Failure(ReconciliationErrors.CountRequired);
        }

        if (r.Kind == ReconciliationKind.BankStatement && r.StatementBalance is null)
        {
            return Result.Failure(ReconciliationErrors.StatementRequired);
        }

        ReconciliationFigures figures = await ReconciliationSnapshot.ComputeAsync(db, fundContext, r, ct);
        string? reason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();
        if (figures.Difference != 0m && reason is null)
        {
            return Result.Failure(ReconciliationErrors.ReasonRequired);
        }

        Result setReasonResult = r.SetReason(reason);
        if (setReasonResult.IsFailure)
        {
            return setReasonResult.Error;
        }

        Result submitResult = r.Submit(figures.SystemBalance, figures.OutstandingIn, figures.OutstandingOut, figures.Difference!.Value,
            Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
        if (submitResult.IsFailure)
        {
            return submitResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Reconciliation.Prepare - <c>POST /{id}/return-to-draft</c>: PendingApproval → Draft, keeping the count,
/// the statement balance and the cleared items, so it can be corrected and submitted again. The way out of O7's
/// <c>SnapshotChanged</c>: a failed approve rolls back entirely (S3), so the return is its own command.</summary>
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

/// <summary>
/// Finance.Reconciliation.Approve - <c>POST /{id}/approve</c>. The order (S1/S2, N3):
/// <list type="number">
/// <item>the reconciliation row <c>FOR UPDATE</c> (R2), then read in scope (404);</item>
/// <item>status PendingApproval (409);</item>
/// <item>O3: the preparer approving is allowed unless <c>Finance.RequireDifferentApprover</c> is true (409
/// <c>Reconciliation.SelfApproval</c>);</item>
/// <item>the account <c>FOR UPDATE</c> (<see cref="MoneyLedgerEngine.LockAccountsAsync"/>) - always, even with no
/// difference, so a transaction approval on the same account is serialised against this one (S1);</item>
/// <item>O7: the figures re-computed under the lock; moved since submit → 409 <c>SnapshotChanged</c>;</item>
/// <item>a non-zero difference: an Adjustment (system, «فروق تسوية» in or out, dated the as-of date, created by the
/// preparer) approved through <see cref="TransactionApproval"/> as a document this command owns (N3: no document lock, no
/// self-approval check; the account lock, the period lock and the conditional update all apply - a negative adjustment on
/// a short account is 409 <c>InsufficientBalance</c>);</item>
/// <item>Approved - from here the period is locked (D-FIN-18).</item>
/// </list>
/// Every step runs in the command's one transaction; any failure rolls all of it back (S3).
/// </summary>
internal sealed class ApproveReconciliationHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ApproveReconciliationCommand, ReconciliationApproved>
{
    public async Task<Result<ReconciliationApproved>> HandleAsync(ApproveReconciliationCommand command, CancellationToken ct = default)
    {
        Reconciliation? r = await ReconciliationLock.LockAndReadAsync(db, fundContext, command.Id, ct);
        if (r is null || (await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, r.FundId, ct)).IsFailure)
        {
            // F3 rule: a handler that writes a money document names its fund gate itself.
            return Result.Failure<ReconciliationApproved>(ReconciliationErrors.NotFound);
        }

        if (r.Status != ReconciliationStatus.PendingApproval)
        {
            return Result.Failure<ReconciliationApproved>(ReconciliationErrors.InvalidTransition);
        }

        var approver = Guid.Parse(currentUser.UserId!);
        // RV5 (FIN-F3): strict maker-checker blocks the maker of the figures (the preparer) as well as the
        // submitter - before, a preparer whose reconciliation someone else submitted could approve their own
        // count. Still only when the setting is on (O3, default off - N5).
        if ((r.PreparedBy == approver || r.SubmittedBy == approver)
            && await FinanceSettingsReader.GetBoolAsync(db, FinanceSettingKeys.RequireDifferentApprover, false, ct))
        {
            return Result.Failure<ReconciliationApproved>(ReconciliationErrors.SelfApproval);
        }

        await MoneyLedgerEngine.LockAccountsAsync(db, [r.AccountId], ct);

        ReconciliationFigures now = await ReconciliationSnapshot.ComputeAsync(db, fundContext, r, ct);
        if (now.SystemBalance != r.SystemBalance || now.OutstandingIn != r.OutstandingIn || now.OutstandingOut != r.OutstandingOut
            || now.Difference != r.Difference)
        {
            return Result.Failure<ReconciliationApproved>(ReconciliationErrors.SnapshotChanged);
        }

        decimal difference = r.Difference!.Value;
        if (difference != 0m && string.IsNullOrWhiteSpace(r.Reason))
        {
            return Result.Failure<ReconciliationApproved>(ReconciliationErrors.ReasonRequired);
        }

        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        FinancialTransaction? adjustment = null;
        if (difference != 0m)
        {
            string code = difference > 0 ? TransactionCategory.SystemCodes.ReconciliationGain : TransactionCategory.SystemCodes.ReconciliationLoss;
            Guid categoryId = await db.TransactionCategories.Where(c => c.Code == code).Select(c => c.Id).FirstAsync(ct);
            FundKind fundKind = await db.Funds.Where(f => f.Id == r.FundId).Select(f => f.Kind).FirstAsync(ct);
            string number = await DocumentNumbering.NextAsync(db, "adj", "ADJ", ct);
            Result<FinancialTransaction> created = FinancialTransaction.NewAdjustment(
                number, r.AsOfDate, Math.Abs(difference), difference > 0 ? (short)1 : (short)-1, r.AccountId, r.FundId, fundKind, categoryId,
                r.Id, $"{r.Number}: {r.Reason}", r.SubmittedBy ?? r.PreparedBy, nowUtc);
            if (created.IsFailure)
            {
                return Result.Failure<ReconciliationApproved>(created.Error);
            }

            adjustment = created.Value!;
            db.FinancialTransactions.Add(adjustment);

            Result<FinancialTransaction> approved = await TransactionApproval.ApproveAsync(
                db, fundContext, adjustment.Id, approver, nowUtc, ct, ownedDocument: adjustment, checkSelfApproval: false);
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
            return approveResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(new ReconciliationApproved(r.Id, difference, adjustment?.Id, adjustment?.Number));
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
