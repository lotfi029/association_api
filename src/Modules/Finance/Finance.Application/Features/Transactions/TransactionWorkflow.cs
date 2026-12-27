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
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Transactions;

/// <summary>
/// Finance.Transactions.Submit - «ترحيل» (NOAPP, owner 2026-12-10: no approval step). Draft → Approved in one call: every
/// rule again (a complete document, active account and fund, a category that fits, a date not in the future, the FR-17
/// early warning for money going out), then the one posting path, <see cref="TransactionApproval"/> (locks, period lock,
/// balance, ledger). A document still PendingApproval from before the change is posted by the same call. The document
/// row is locked first.
/// </summary>
internal sealed class SubmitTransactionHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider timeProvider,
    ISupplierDirectory suppliers, IFamilyDirectory beneficiaries)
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

        Result posted = await TransactionSubmit.SubmitAndPostAsync(
            db, fundContext, timeProvider, suppliers, beneficiaries, doc, Guid.Parse(currentUser.UserId!), new FundConsentBudget(command.Consent), ct);
        if (posted.IsFailure)
        {
            return posted;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>
/// The one «ترحيل» money path (owner, NWF N3 plan: never copied). The caller holds the document's row lock
/// (<see cref="TransactionLock"/>) and read it after the lock; this runs every submit rule again and posts through
/// <see cref="TransactionApproval"/>. It does not save: the caller does, in the same transaction. Used by
/// <see cref="SubmitTransactionHandler"/> and by the NWF expense press.
/// </summary>
internal static class TransactionSubmit
{
    public static async Task<Result> SubmitAndPostAsync(
        FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ISupplierDirectory suppliers,
        IFamilyDirectory beneficiaries, FinancialTransaction doc, Guid caller, FundConsentBudget consent, CancellationToken ct)
    {
        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (doc.Status == TransactionStatus.PendingApproval)
        {
            // A document that waited for approval before NOAPP: its submit checks ran then; post it now.
            return await PostAsync(db, fundContext, suppliers, beneficiaries, doc, caller, nowUtc, consent, ct);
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

        if (doc.Type is TransactionType.Reversal or TransactionType.Adjustment)
        {
            // A reversal mirrors an approved document (its checks are ReversalRules' and the posting's own); an
            // adjustment is the reconciliation's. Neither has an income/expense rule set - post it.
            Result moved = doc.Submit(caller, nowUtc);
            return moved.IsFailure ? moved : await PostAsync(db, fundContext, suppliers, beneficiaries, doc, caller, nowUtc, consent, ct);
        }

        if (doc.Type == TransactionType.Transfer)
        {
            Result<DocumentPlace> transfer = await TransferRules.CheckAsync(
                db, fundContext, timeProvider, doc.Date, doc.FromAccountId, doc.ToAccountId, doc.FundId, complete: true, ct);
            if (transfer.IsFailure)
            {
                return transfer;
            }
        }
        else if (doc.Type == TransactionType.FundTransfer)
        {
            Result<DocumentPlace> transfer = await FundTransferRules.CheckAsync(
                db, fundContext, timeProvider, doc.Date, doc.AccountId, doc.FundId, doc.ToFundId!.Value, complete: true, ct);
            if (transfer.IsFailure)
            {
                return transfer;
            }
        }
        else
        {
            Result<DocumentPlace> checkd = await TransactionRules.CheckIncomeOrExpenseAsync(
                db, fundContext, timeProvider, new TransactionRefs(suppliers, beneficiaries), doc.Type,
                doc.Date, doc.AccountId, doc.FundId, doc.CategoryId, doc.PaymentMethod, doc.SourceSupplierId, doc.PayeeSupplierId, doc.PayeeFamilyId,
                allowReservedCategory: TransactionRules.UsesSystemPath(doc), ct);
            if (checkd.IsFailure)
            {
                return checkd;
            }

            if (doc.SettlesEntryId is Guid entryId)
            {
                Result<SettlementTarget> settles = await SettlementRules.CheckAsync(db, fundContext, doc.Type, entryId, doc.FundId, doc.Amount, doc.Id, ct);
                if (settles.IsFailure)
                {
                    return settles;
                }
            }
        }

        if (doc.Type is TransactionType.Expense or TransactionType.Transfer)
        {
            Guid outflowAccount = (doc.FromAccountId ?? doc.AccountId)!.Value;
            decimal balance = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
                .Where(a => a.Id == outflowAccount).Select(a => a.Balance).FirstAsync(ct);
            decimal reserved = await TransactionRules.PendingOutflowAsync(db, outflowAccount, doc.Id, ct);
            if (doc.Amount > balance - reserved)
            {
                return Result.Failure(FinanceErrors.InsufficientBalance);
            }
        }

        Result submitResult = doc.Submit(caller, nowUtc);
        if (submitResult.IsFailure)
        {
            return submitResult.Error;
        }

        return await PostAsync(db, fundContext, suppliers, beneficiaries, doc, caller, nowUtc, consent, ct);
    }

    private static async Task<Result> PostAsync(
        FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IFamilyDirectory beneficiaries,
        FinancialTransaction doc, Guid caller, DateTime nowUtc, FundConsentBudget consent, CancellationToken ct)
    {
        // The row is already locked (above): the owned document skips the second lock; scope, status, loan / entry
        // locks, account lock, period lock and posting are TransactionApproval's (R2/R4/S1).
        Result<FinancialTransaction> posted = await TransactionApproval.ApproveAsync(
            db, fundContext, doc.Id, caller, nowUtc, ct, ownedDocument: doc, suppliers: suppliers, families: beneficiaries, consent: consent);
        return posted.IsFailure ? posted : Result.Success();
    }
}


internal sealed class CancelTransactionValidator : AbstractValidator<CancelTransactionCommand>
{
    public CancelTransactionValidator() => RuleFor(c => c.Reason).MaximumLength(500);
}

/// <summary>
/// Finance.Transactions.Cancel. Draft or PendingApproval → Cancelled (plan §2): by the creator, or by a
/// <c>Transactions.Submit</c> holder (NOAPP: the one who posts may also drop it); a system-generated draft by any <c>Transactions.Create</c> holder, with a reason (400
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
        bool isApprover = currentUser.HasPermission(FinancePermissions.Transactions.Submit);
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
