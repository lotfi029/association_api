using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Loans;
using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Transactions;

/// <summary>
/// Finance.Transactions.Submit. Draft → PendingApproval, after every rule again (plan §2 Submit): a complete document (a
/// system draft needs its account and an amount now), active account and fund, a category that fits, a date not in the
/// future, and for money going out (an expense, a transfer) the FR-17 early warning:
/// <c>amount ≤ balance − Σ other pending outflows of that account</c> (reversals included, R3) → else 409
/// <c>Finance.InsufficientBalance</c>. The document row is locked first.
/// </summary>
internal sealed class SubmitTransactionHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    ISupplierDirectory suppliers, IFamilyDirectory beneficiaries, IKitchenDirectory kitchens, IKitchenSeasonReader seasons)
    : ICommandHandler<SubmitTransactionCommand>
{
    public async Task<Result> HandleAsync(SubmitTransactionCommand command, CancellationToken ct = default)
    {
        await TransactionLock.LockAsync(db, command.Id, ct);
        FinancialTransaction? doc = await db.FinancialTransactions.ApplyFundScope(fundContext).FirstOrDefaultAsync(t => t.Id == command.Id, ct);
        if (doc is null)
        {
            return Result.Failure(TransactionErrors.NotFound);
        }

        if (doc.Status != TransactionStatus.Draft)
        {
            return Result.Failure(TransactionErrors.InvalidTransition);
        }

        // F6: checked first - a vendor-receipt draft «بلا سعر» (amount 0, no account yet) must say "set the amount", not
        // "pick an account".
        if (doc.Amount <= 0)
        {
            return Result.Failure(TransactionErrors.AmountRequired);
        }

        Guid outflowAccount;
        if (doc.Type == TransactionType.Transfer)
        {
            Result<TransferAccounts> transfer = await TransferRules.CheckAsync(
                db, fundContext, timeProvider, doc.Date, doc.FromAccountId, doc.ToAccountId, doc.PaymentMethod, ct);
            if (transfer.IsFailure)
            {
                return transfer;
            }

            outflowAccount = transfer.Value!.From.Id;
        }
        else
        {
            Result<ResolvedAccount> checkd = await TransactionRules.CheckIncomeOrExpenseAsync(
                db, fundContext, timeProvider, new TransactionRefs(suppliers, beneficiaries, kitchens, seasons), doc.Type,
                doc.Date, doc.AccountId, doc.CategoryId, doc.PaymentMethod, doc.SourceSupplierId, doc.PayeeSupplierId, doc.PayeeFamilyId,
                doc.KitchenId, doc.SeasonId, allowReservedCategory: TransactionRules.UsesSystemPath(doc), ct);
            if (checkd.IsFailure)
            {
                return checkd;
            }

            outflowAccount = checkd.Value!.Id;

            if (doc.SettlesEntryId is Guid entryId)
            {
                Result<SettlementTarget> settles = await SettlementRules.CheckAsync(db, fundContext, doc.Type, entryId, checkd.Value!.FundId, doc.Amount, doc.Id, ct);
                if (settles.IsFailure)
                {
                    return settles;
                }
            }
        }

        if (doc.Type is TransactionType.Expense or TransactionType.Transfer)
        {
            decimal balance = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
                .Where(a => a.Id == outflowAccount).Select(a => a.Balance).FirstAsync(ct);
            decimal reserved = await TransactionRules.PendingOutflowAsync(db, outflowAccount, doc.Id, ct);
            if (doc.Amount > balance - reserved)
            {
                return Result.Failure(FinanceErrors.InsufficientBalance);
            }
        }

        Result submitResult = doc.Submit(Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
        if (submitResult.IsFailure)
        {
            return submitResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Transactions.Approve. Every document type, one path: <see cref="TransactionApproval"/>.</summary>
internal sealed class ApproveTransactionHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ApproveTransactionCommand>
{
    public async Task<Result> HandleAsync(ApproveTransactionCommand command, CancellationToken ct = default)
    {
        // Lock, scope, status, self-approval, account lock, period lock and posting are all TransactionApproval's (R2/R4/S1).
        Result<FinancialTransaction> approved = await TransactionApproval.ApproveAsync(
            db, fundContext, command.Id, Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime, ct);
        if (approved.IsFailure)
        {
            return approved;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class RejectTransactionValidator : AbstractValidator<RejectTransactionCommand>
{
    public RejectTransactionValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الرفض مطلوب.").MaximumLength(500);
}

/// <summary>Finance.Transactions.Approve (approve + reject, plan §4). PendingApproval → Rejected (final), with a reason.
/// Nothing is posted. The document row is locked first (R2).</summary>
internal sealed class RejectTransactionHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<RejectTransactionCommand>
{
    public async Task<Result> HandleAsync(RejectTransactionCommand command, CancellationToken ct = default)
    {
        await TransactionLock.LockAsync(db, command.Id, ct);
        FinancialTransaction? doc = await db.FinancialTransactions.ApplyFundScope(fundContext).FirstOrDefaultAsync(t => t.Id == command.Id, ct);
        if (doc is null || !fundContext.CanAccess(doc.FundId) || doc.ToFundId is Guid toFund && !fundContext.CanAccess(toFund))
        {
            return Result.Failure(TransactionErrors.NotFound);
        }

        if (doc.Status != TransactionStatus.PendingApproval)
        {
            return Result.Failure(TransactionErrors.InvalidTransition);
        }

        Result rejectResult = doc.Reject(Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime, command.Reason.Trim());
        if (rejectResult.IsFailure)
        {
            return rejectResult.Error;
        }

        await LoanLedger.ReturnPayoutAsync(db, fundContext, doc, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CancelTransactionValidator : AbstractValidator<CancelTransactionCommand>
{
    public CancelTransactionValidator() => RuleFor(c => c.Reason).MaximumLength(500);
}

/// <summary>
/// Finance.Transactions.Cancel. Draft or PendingApproval → Cancelled (plan §2): by the creator, or by a
/// <c>Transactions.Approve</c> holder; a system-generated draft by any <c>Transactions.Create</c> holder, with a reason (400
/// <c>Finance.ReasonRequired</c> without one). Anyone else: 403 <c>Finance.NotCreator</c>. The document row is locked first.
/// A transfer needs BOTH funds in scope (FIN-FIX-1 C3) - the same 404 check as Approve and Reject; seeing it from one side
/// is not enough to act on it.
/// </summary>
internal sealed class CancelTransactionHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CancelTransactionCommand>
{
    public async Task<Result> HandleAsync(CancelTransactionCommand command, CancellationToken ct = default)
    {
        await TransactionLock.LockAsync(db, command.Id, ct);
        FinancialTransaction? doc = await db.FinancialTransactions.ApplyFundScope(fundContext).FirstOrDefaultAsync(t => t.Id == command.Id, ct);
        if (doc is null || !fundContext.CanAccess(doc.FundId) || doc.ToFundId is Guid toFund && !fundContext.CanAccess(toFund))
        {
            return Result.Failure(TransactionErrors.NotFound);
        }

        if (doc.Status is not (TransactionStatus.Draft or TransactionStatus.PendingApproval))
        {
            return Result.Failure(TransactionErrors.InvalidTransition);
        }

        var caller = Guid.Parse(currentUser.UserId!);
        bool isCreator = doc.CreatedBy == caller;
        bool isApprover = currentUser.HasPermission(FinancePermissions.Transactions.Approve);
        bool systemDraftByCreator = doc.IsSystemGenerated && currentUser.HasPermission(FinancePermissions.Transactions.Create);
        if (!isCreator && !isApprover && !systemDraftByCreator)
        {
            return Result.Failure(TransactionErrors.NotCreator);
        }

        string? reason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();
        if (doc.IsSystemGenerated && !isCreator && reason is null)
        {
            return Result.Failure(TransactionErrors.ReasonRequired);
        }

        Result cancelResult = doc.Cancel(caller, timeProvider.GetUtcNow().UtcDateTime, reason);
        if (cancelResult.IsFailure)
        {
            return cancelResult.Error;
        }

        await LoanLedger.ReturnPayoutAsync(db, fundContext, doc, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
