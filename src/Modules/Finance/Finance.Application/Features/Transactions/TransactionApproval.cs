using BuildingBlocks;
using BuildingBlocks.Persistence;
using Finance.Application.Features.Entries;
using Finance.Application.Features.Loans;
using Finance.Application.Features.SponsorMonth;
using Finance.Application.Features.Sponsorships;
using Finance.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Settings;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using Finance.Infrastructure.Settings;
using Finance.Infrastructure.Sponsorships;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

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
}

/// <summary>
/// The one approval path of every money document - income, expense, transfer, adjustment and reversal; the approve
/// endpoint, sponsorship payments (F5) and the reconciliation adjustment (F7) all come through here. The order is R4/S1:
/// <list type="number">
/// <item><c>FOR UPDATE</c> on the document (R2) - skipped for a new document the caller already owns (N3: the reconciliation
/// adjustment, serialised by the reconciliation row lock).</item>
/// <item>fund scope, both sides of a transfer - 404, never 409 for an out-of-scope document;</item>
/// <item>status PendingApproval - 409 <c>Finance.InvalidTransition</c>;</item>
/// <item>O3 self-approval - 409 <c>Finance.SelfApproval</c>, only when <c>Finance.RequireDifferentApprover</c> is true;</item>
/// <item>(F5) the sponsorship installments of a payment or its reversal - S2's order: document → installments → accounts;</item>
/// <item>(rev. 2) the loan row and its installments of a payout, a collection or the reversal of one - plan §6's order:
/// document → (sponsorship) → loan → loan installments → accounts; the checks (payout pending, overpay re-check,
/// no live collection on a payout reversal) run before anything is posted;</item>
/// <item><see cref="MoneyLedgerEngine.LockAccountsAsync"/>;</item>
/// <item>active account and fund - 409 (S1: after the account lock);</item>
/// <item>(FIN-FIX-1 C6) a reversal is re-dated to today and its postings rebuilt;</item>
/// <item>period lock - 409 <c>Finance.PeriodReconciled</c> (S1: after the account lock);</item>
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
        FinancialTransaction? ownedDocument = null, bool checkSelfApproval = true)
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

        if (checkSelfApproval
            && (doc.CreatedBy ?? doc.SubmittedBy) == approverId
            && await FinanceSettingsReader.GetBoolAsync(db, FinanceSettingKeys.RequireDifferentApprover, false, ct))
        {
            return Result.Failure<FinancialTransaction>(TransactionErrors.SelfApproval);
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

        // F5 (S2): a sponsorship payment, or the reversal of one, locks the sponsorship row and its installments here -
        // after the document, before the accounts - and plans its FIFO allocation before anything is posted.
        Guid? sponsorshipId = doc.Type == TransactionType.Income ? doc.SponsorshipId
            : doc.Type == TransactionType.Reversal && original?.Type == TransactionType.Income ? original.SponsorshipId
            : null;
        SponsorshipState? sponsorship = null;
        PaymentPlan? plan = null;
        if (sponsorshipId is Guid sid)
        {
            sponsorship = await SponsorshipLedger.LockAsync(db, fundContext, sid, ct);
            if (sponsorship is null)
            {
                return Result.Failure<FinancialTransaction>(TransactionErrors.NotFound);
            }

            if (sponsorship.Sponsorship.IsMonthly)
            {
                // SPM (M4, D-15): a Monthly sponsorship's income (a legacy one still pending at cutover) is never allocated:
                // approved, it counts in the sponsor's balance; its reversal touches no installment.
                sponsorship = null;
            }
            else if (doc.Type == TransactionType.Income)
            {
                // BS-A9 (D1): FIFO over every open row - started months first, then the coming ones (an advance). D1b/P2:
                // an Active open-ended sponsorship grows its schedule ahead to absorb a leftover (60 ahead, 600 rows),
                // here under the locks already held; then it is planned again. The rest stays plain income.
                plan = SponsorshipLedger.PlanPayment(sponsorship, doc.Amount);
                if (plan.Unallocated > 0 && SponsorshipScheduleExtender.ExtendToAbsorb(
                        db, sponsorship.Sponsorship, sponsorship.Installments, plan.Unallocated, OrganizationCalendar.ToLocalDate(new DateTimeOffset(nowUtc, TimeSpan.Zero))) > 0)
                {
                    plan = SponsorshipLedger.PlanPayment(sponsorship, doc.Amount);
                }
            }
        }

        // RVF (H2/H3): the reversal of a monthly-model sponsor payment takes the sponsor key (document → sponsor key → accounts)
        // and finds the Balance credits that the lost payment would leave unfunded; they are cancelled once approved.
        List<Domain.Sponsorships.SponsorMonthCredit> sponsorCreditsToCancel = [];
        if (doc.Type == TransactionType.Reversal && original is { IsSponsorPayment: true, SourceSupplierId: Guid reversedSponsorId })
        {
            await SponsorLock.AcquireAsync(db, reversedSponsorId, ct);
            sponsorCreditsToCancel = await SponsorPaymentReversal.CreditsToCancelAsync(db, reversedSponsorId, original.Id, tracked: true, ct);
        }

        // Rev. 2 (§3.1-3.2): a loan payout or collection, or the reversal of one, locks the loan row and its installments
        // here - after the document (and the sponsorship branch, exclusive by CK_FinancialTransactions_OneLink), before the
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

        IReadOnlyList<Posting> postings = TransactionPostings.For(doc, original);
        Guid[] accountIds = [.. postings.Select(p => p.AccountId).Distinct()];
        await MoneyLedgerEngine.LockAccountsAsync(db, accountIds, ct);

        var states = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => accountIds.Contains(a.Id))
            .Join(db.Funds, a => a.FundId, f => f.Id, (a, f) => new { a.Id, a.IsActive, a.FundId, FundActive = f.IsActive })
            .ToListAsync(ct);
        if (states.Count != accountIds.Length)
        {
            return Result.Failure<FinancialTransaction>(TransactionErrors.NotFound);
        }

        if (states.Any(s => !s.IsActive))
        {
            return Result.Failure<FinancialTransaction>(FinanceErrors.AccountInactive);
        }

        if (states.Any(s => !s.FundActive))
        {
            return Result.Failure<FinancialTransaction>(FinanceErrors.FundInactive);
        }

        // RV5 (FIN-F5): the document copied its fund from the account when it was drafted. An account's fund can
        // change only while nothing references it (UpdateAccount, now under the account lock), but a draft created
        // concurrently with that change could still carry the old fund - re-checked here, under the account lock.
        foreach ((Guid? accountId, Guid? fundId) in new[] { (doc.AccountId, (Guid?)doc.FundId), (doc.FromAccountId, doc.FundId), (doc.ToAccountId, doc.ToFundId) })
        {
            if (accountId is Guid a && fundId is Guid expected && states.FirstOrDefault(s => s.Id == a) is { } state && state.FundId != expected)
            {
                return Result.Failure<FinancialTransaction>(FinanceErrors.AccountFundChanged);
            }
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
        DateOnly date = doc.Date;
        if (await db.Reconciliations.ApplyFundScope(fundContext).AnyAsync(r =>
                accountIds.Contains(r.AccountId) && r.Status == ReconciliationStatus.Approved && r.AsOfDate >= date, ct))
        {
            return Result.Failure<FinancialTransaction>(TransactionErrors.PeriodReconciled);
        }

        Result posted = await MoneyLedgerEngine.PostAsync(db, postings, approverId, nowUtc, ct);
        if (posted.IsFailure)
        {
            return Result.Failure<FinancialTransaction>(posted.Error);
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


        foreach (Domain.Sponsorships.SponsorMonthCredit credit in sponsorCreditsToCancel)
        {
            Result cancelCreditResult = credit.Cancel(approverId, nowUtc, SponsorPaymentReversal.Note(doc.Number));
            if (cancelCreditResult.IsFailure)
            {
                return cancelCreditResult.Error;
            }
        }

        if (sponsorship is not null)
        {
            if (plan is not null)
            {
                SponsorshipLedger.ApplyPayment(db, sponsorship, doc.Id, plan, OrganizationCalendar.ToLocalDate(new DateTimeOffset(nowUtc, TimeSpan.Zero)), nowUtc);
            }
            else if (original is not null)
            {
                SponsorshipLedger.Unallocate(sponsorship, original.Id, doc.Id, nowUtc);
            }
        }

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
                LoanLedger.CancelPayout(db, loan);
            }
            else if (original is not null)
            {
                await LoanLedger.UnallocateAsync(db, fundContext, loan, original.Id, doc.Id, nowUtc, ct);
            }
        }

        return Result.Success(doc);
    }
}
