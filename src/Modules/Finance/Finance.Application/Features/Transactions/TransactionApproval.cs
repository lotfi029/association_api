using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Events;
using Beneficiaries.Contracts.Needs;
using BuildingBlocks;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using Finance.Application.Features.Entries;
using Finance.Application.Features.Loans;
using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Settings;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using Finance.Infrastructure.Parties;
using Finance.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Transactions;

/// <summary>R2: the document row lock - always the FIRST read of a document that an action is about to change.</summary>
internal static class TransactionLock
{
    /// <summary><c>SELECT … FOR UPDATE</c> on one document (the Kitchen <c>ConfirmMealDistribution</c> shape: lock by id, then
    /// read the row normally). The caller reads the entity AFTER this call, never before, so the tracked values are the ones
    /// committed by whoever held the lock last (the "reader after lock" rule).</summary>
    public static Task LockAsync(FinanceDbContext db, Guid transactionId, CancellationToken ct) =>
        db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"FinancialTransactions\" WHERE \"Id\" = {transactionId} FOR UPDATE")
            .ToListAsync(ct);

    /// <summary>Several documents in one statement, always in the order of their ids, so two presses over the same rows never
    /// wait for each other in a circle.</summary>
    public static Task LockAsync(FinanceDbContext db, Guid[] transactionIds, CancellationToken ct) =>
        db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"FinancialTransactions\" WHERE \"Id\" = ANY({transactionIds}) ORDER BY \"Id\" FOR UPDATE")
            .ToListAsync(ct);
}

/// <summary>
/// The one posting path of every money document - income, expense, transfer, adjustment and reversal; submit («ترحيل»,
/// NOAPP: no separate approval) and the reconciliation adjustment (F7) all come through here. The order is R4/S1:
/// <list type="number">
/// <item><c>FOR UPDATE</c> on the document (R2) - skipped for a new document the caller already owns (N3: the reconciliation
/// adjustment, serialised by the reconciliation row lock).</item>
/// <item>fund scope, both sides of a transfer - 404, never 409 for an out-of-scope document;</item>
/// <item>status PendingApproval - 409 <c>Finance.InvalidTransition</c>;</item>
/// <item>(rev. 2) the loan row and its installments of a payout, a collection or the reversal of one - plan §6's order:
/// document → loan → loan installments → accounts; the checks (payout pending, overpay re-check,
/// no live collection on a payout reversal) run before anything is posted;</item>
/// <item><see cref="MoneyLedgerEngine.LockAccountsAsync"/>;</item>
/// <item>active accounts - 409 (S1: after the account lock);</item>
/// <item>(FIN-FIX-1 C6) a reversal is re-dated to today and its postings rebuilt;</item>
/// <item>period lock - 409 <c>Finance.PeriodReconciled</c> (S1: after the account lock);</item>
/// <item>(PTY) <see cref="PartyLedgerWriter.PlanAsync"/> - before the account lock; its rows are staged right after the post;</item>
/// <item><see cref="FundCover.DecideAsync"/> - locks the document's funds, the last lock: active - 409 <c>Finance.FundInactive</c> - and
/// enough, or the rest from the general fund, or a confirmed below zero - 409 <c>Finance.FundShort</c>;</item>
/// <item>the transfer that brings the rest, or the reversal of the one the original came with, joins this document
/// (<see cref="LinkedTransfers"/>): both post in one call;</item>
/// <item><see cref="MoneyLedgerEngine.PostAsync"/> - 409 <c>Finance.InsufficientBalance</c>/<c>AccountInactive</c>;</item>
/// <item>status + history, and a reversal marks its original.</item>
/// </list>
/// Nothing here opens a transaction: the command's decorator transaction rolls every step back on a failure <c>Result</c>
/// (S3). The caller saves.
/// </summary>
internal static class TransactionApproval
{
    public static async Task<Result<FinancialTransaction>> ApproveAsync(
        FinanceDbContext db, IFundContext fundContext, Guid transactionId, Guid approverId, DateTime nowUtc, CancellationToken ct,
        FinancialTransaction? ownedDocument = null, ISupplierDirectory? suppliers = null, IFamilyDirectory? families = null,
        FundConsentBudget? consent = null)
    {
        FinancialTransaction? doc = ownedDocument;
        if (doc is null)
        {
            await TransactionLock.LockAsync(db, transactionId, ct);
            doc = await db.FinancialTransactions.ApplyFundScope(fundContext).FirstOrDefaultAsync(t => t.Id == transactionId, ct);
        }

        // Approving a transfer needs BOTH funds in scope (plan §4); the list is visible from either side.
        if (doc is null || !fundContext.CanAccess(doc.FundId) || doc.ToFundId is Guid toFund && !fundContext.CanAccess(toFund))
        {
            return Result.Failure<FinancialTransaction>(TransactionErrors.NotFound);
        }

        if (doc.Status != TransactionStatus.PendingApproval)
        {
            return Result.Failure<FinancialTransaction>(TransactionErrors.InvalidTransition);
        }

        Result pocket = await PocketRules.CheckAsync(db, fundContext, suppliers, doc, ct);
        if (pocket.IsFailure)
        {
            return pocket.Error;
        }

        FinancialTransaction? original = null;
        if (doc.Type == TransactionType.Reversal)
        {
            original = await db.FinancialTransactions.FirstOrDefaultAsync(t => t.Id == doc.ReversesTransactionId, ct);
            if (original is null || original.Status != TransactionStatus.Approved || original.ReversedByTransactionId is not null)
            {
                return Result.Failure<FinancialTransaction>(TransactionErrors.AlreadyReversed);
            }
        }

        // Rev. 2 (§3.1-3.2): a loan payout or collection, or the reversal of one, locks the loan row and its installments
        // here - after the document, before the
        // accounts - and checks it before anything is posted.
        Guid? loanId = doc.Type is TransactionType.Income or TransactionType.Expense ? doc.LoanId
            : doc.Type == TransactionType.Reversal ? original?.LoanId
            : null;
        LoanState? loan = null;
        LoanCollectionPlan? loanPlan = null;
        if (loanId is Guid lid)
        {
            loan = await LoanLedger.LockAsync(db, fundContext, lid, ct);
            if (loan is null)
            {
                return Result.Failure<FinancialTransaction>(TransactionErrors.NotFound);
            }

            // R2-FIX-1 (I-4): a payout reversal waits for the loan's pending collections (read after the loan lock).
            decimal pending = doc.Type == TransactionType.Reversal && original?.Type == TransactionType.Expense
                ? await LoanLedger.PendingCollectionsAsync(db, fundContext, lid, null, ct)
                : 0m;
            Result<LoanCollectionPlan?> checkedLoan = LoanLedger.CheckApproval(loan, doc, original, pending);
            if (checkedLoan.IsFailure)
            {
                return Result.Failure<FinancialTransaction>(checkedLoan.Error);
            }

            loanPlan = checkedLoan.Value;
        }

        // Rev. 2 (§3.4 Settlement): a settling document, or the reversal of one, locks its entry here - after the document
        // (and the loan branch, exclusive), before the accounts - and re-checks what is still open.
        Guid? settledEntryId = doc.Type is TransactionType.Income or TransactionType.Expense ? doc.SettlesEntryId
            : doc.Type == TransactionType.Reversal ? original?.SettlesEntryId
            : null;
        Domain.Entries.SimpleEntry? settled = null;
        if (settledEntryId is Guid sid2)
        {
            await EntryLock.LockAsync(db, [sid2], ct);
            settled = await db.SimpleEntries.ApplyFundScope(fundContext).FirstOrDefaultAsync(e => e.Id == sid2, ct);
            if (settled is null)
            {
                return Result.Failure<FinancialTransaction>(TransactionErrors.NotFound);
            }

            if (doc.Type != TransactionType.Reversal
                && (settled.Status != Domain.Enums.EntryStatus.Approved || settled.OpenAmount is not decimal open || doc.Amount > open))
            {
                return Result.Failure<FinancialTransaction>(EntryErrors.OverSettled);
            }
        }

        // PTY: the party rows are planned (accounts opened, giving pockets locked and checked) after the document, loan and
        // entry locks and before the account locks - document → loan / entry → party pockets → accounts.
        Result<PartyPlan> partyPlan = await PartyLedgerWriter.PlanAsync(db, doc, original, suppliers, nowUtc, ct, families);
        if (partyPlan.IsFailure)
        {
            return Result.Failure<FinancialTransaction>(partyPlan.Error);
        }

        IReadOnlyList<Posting> postings = TransactionPostings.For(doc, original);
        Guid[] accountIds = [.. postings.Select(p => p.AccountId).Distinct()];
        await MoneyLedgerEngine.LockAccountsAsync(db, accountIds, ct);

        List<bool> states = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => accountIds.Contains(a.Id)).Select(a => a.IsActive).ToListAsync(ct);
        if (states.Count != accountIds.Length)
        {
            return Result.Failure<FinancialTransaction>(TransactionErrors.NotFound);
        }

        if (states.Contains(false))
        {
            return Result.Failure<FinancialTransaction>(FinanceErrors.AccountInactive);
        }

        // FIN-FIX-1 (C6): a reversal is dated the day it is approved - after the account lock, before the period lock - and
        // its postings are rebuilt with that date (same accounts, new date). A reconciliation approved while it waited can
        // then never lock it; one as of today still does (the lock is AsOfDate >= Date).
        if (doc.Type == TransactionType.Reversal)
        {
            Result redateReversalResult = doc.RedateReversal(OrganizationCalendar.ToLocalDate(new DateTimeOffset(nowUtc, TimeSpan.Zero)));
            if (redateReversalResult.IsFailure)
            {
                return redateReversalResult.Error;
            }

            postings = TransactionPostings.For(doc, original);
        }

        // D-FIN-18: an approved reconciliation of any touched account at a date on or after this document's date locks it.
        // A reversal is dated today (R11, C6 above), so reversing an old document is never blocked by an old reconciliation.
        // The accounts are in scope (above); a check locks its dates for everyone, whatever fund it was made under.
        DateOnly date = doc.Date;
        if (await WholeAccount.Reconciliations(db, accountIds)
                .AnyAsync(r => r.Status == ReconciliationStatus.Approved && r.AsOfDate >= date, ct))
        {
            return Result.Failure<FinancialTransaction>(TransactionErrors.PeriodReconciled);
        }

        // The general fund's part of the original goes back with it, and counts in what the funds are left with.
        Result<LinkedTransfer?> linked = await LinkedTransfers.ReverseAsync(db, fundContext, doc, original, approverId, nowUtc, ct);
        if (linked.IsFailure)
        {
            return linked.Error;
        }

        Result<FundDecision> funds = await FundCover.DecideAsync(
            db, fundContext, doc, [.. postings, .. linked.Value?.Postings ?? []],
            consent ?? new FundConsentBudget(null), ct);
        if (funds.IsFailure)
        {
            return funds.Error;
        }

        FundDecision decision = funds.Value!;
        if (decision.Rest > 0)
        {
            linked = await LinkedTransfers.TakeRestAsync(db, doc, decision, approverId, nowUtc, ct);
            if (linked.IsFailure)
            {
                return linked.Error;
            }
        }

        Result posted = await MoneyLedgerEngine.PostAsync(
            db, [.. postings, .. linked.Value?.Postings ?? []], approverId, nowUtc, ct,
            mayGoBelowZero: decision.BelowZero || decision.GeneralBelowZero);
        if (posted.IsFailure)
        {
            return Result.Failure<FinancialTransaction>(posted.Error);
        }

        PartyLedgerWriter.Stage(db, partyPlan.Value!, postings, doc, approverId, nowUtc);
        if (linked.Value is { } transfer)
        {
            PartyLedgerWriter.Stage(db, new PartyPlan([], partyPlan.Value!.AssociationAccountId), transfer.Postings, transfer.Document, approverId, nowUtc);
        }

        if (decision.GeneralBelowZero || decision.BelowZero && doc.Type != TransactionType.Adjustment)
        {
            Result confirmed = doc.ConfirmBelowZero(approverId);
            if (confirmed.IsFailure)
            {
                return confirmed.Error;
            }
        }

        Result approveResult = doc.Approve(approverId, nowUtc);
        if (approveResult.IsFailure)
        {
            return approveResult.Error;
        }

        if (original is not null)
        {
            Result markReversedByResult = original.MarkReversedBy(doc.Id);
            if (markReversedByResult.IsFailure)
            {
                return markReversedByResult.Error;
            }
        }

        await StageNeedEventsAsync(db, doc, original, nowUtc, ct);

        if (settled is not null)
        {
            if (doc.Type == TransactionType.Reversal)
            {
                Result unsettleResult = settled.Unsettle(doc.Amount);
                if (unsettleResult.IsFailure)
                {
                    return unsettleResult.Error;
                }

            }
            else
            {
                Result settleResult = settled.Settle(doc.Amount);
                if (settleResult.IsFailure)
                {
                    return settleResult.Error;
                }

            }
        }

        if (loan is not null)
        {
            if (doc.Type == TransactionType.Expense)
            {
                LoanLedger.ApplyPayout(db, loan);
            }
            else if (doc.Type == TransactionType.Income && loanPlan is not null)
            {
                LoanLedger.ApplyCollection(db, loan, doc.Id, loanPlan, nowUtc);
            }
            else if (original?.Type == TransactionType.Expense)
            {
                LoanLedger.CancelPayout(loan);
            }
            else if (original is not null)
            {
                await LoanLedger.UnallocateAsync(db, fundContext, loan, original.Id, doc.Id, nowUtc, ct);
            }
        }

        return Result.Success(doc);
    }

    /// <summary>NWF N3 (S1): the one place an expense made from needs tells Beneficiaries. A posted expense with
    /// <c>TransactionNeeds</c> completes its needs; a posted reversal of one reverses them (under NOAPP the reversal is a Draft
    /// until it posts here, so a cancelled Draft reversal changes nothing). The event names the ORIGINAL expense (the need
    /// keeps that document); the reversal's number travels as <c>ReversalNumber</c>. Staged on this context's outbox, so it
    /// commits with the posting.</summary>
    private static async Task StageNeedEventsAsync(
        FinanceDbContext db, FinancialTransaction doc, FinancialTransaction? original, DateTime nowUtc, CancellationToken ct)
    {
        FinancialTransaction expense = original ?? doc;
        if (expense.Type != TransactionType.Expense)
        {
            return;
        }

        List<Guid> needIds = await db.TransactionNeeds.AsNoTracking()
            .Where(n => n.TransactionId == expense.Id).OrderBy(n => n.NeedId).Select(n => n.NeedId).ToListAsync(ct);
        if (needIds.Count == 0)
        {
            return;
        }

        if (original is null)
        {
            db.Outbox().Enqueue(new NeedDocumentCompleted(
                Guid.CreateVersion7(), nowUtc, needIds, NeedDocTypes.Expense, doc.Id, doc.Number, doc.Date));
            return;
        }

        db.Outbox().Enqueue(new NeedDocumentReversed(
            Guid.CreateVersion7(), nowUtc, needIds, NeedDocTypes.Expense, original.Id, original.Number, doc.Number, doc.Date, doc.ReversalReason));
    }
}
