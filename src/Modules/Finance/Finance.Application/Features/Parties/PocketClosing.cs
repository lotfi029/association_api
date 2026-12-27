using BuildingBlocks;
using BuildingBlocks.Persistence;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Parties;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Domain.Parties;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using Finance.Infrastructure.Parties;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Parties;

/// <summary>
/// The end of a program's pocket (association_docs#221): what is left moves to another fund, one transfer for each account that holds
/// some of it, and the pocket stops - in the caller's one transaction. Refused while a document waits on the pocket. A stopped
/// pocket refuses every posting, so nothing of a closed program is reversed later.
/// <para>
/// Every account is locked before the two funds (the order every posting takes), and the parts are read under those locks: money that
/// comes in at the same moment is either moved with the rest or refused by the stopped pocket.
/// </para>
/// </summary>
internal static class PocketClosing
{
#pragma warning disable AMS0002 // the pocket of the program the caller closes: whether it holds money is told to whoever closes it, figures only through CanSeeMoney
    public static async Task<PocketCloseCheck> CheckAsync(FinanceDbContext db, IFundContext fundContext, Guid pocketId, CancellationToken ct)
    {
        List<FundAccountPart> parts = await FundBalances.PartsAsync(db, db.MoneyLedger.AsNoTracking().Where(e => e.FundId == pocketId), ct);
        decimal total = parts.Sum(p => p.Amount);
        bool figures = fundContext.CanSeeMoney(pocketId);
        return new PocketCloseCheck(
            total != 0m, await FundWaiting.On(db.FinancialTransactions, [pocketId]).CountAsync(ct),
            fundContext.CanTakeFromPockets && fundContext.CanAccess(pocketId), figures ? total : null,
            figures ? [.. parts.Where(p => p.Amount != 0m).Select(p => new PocketPart(p.Account.NameAr, p.Amount))] : []);
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // as CheckAsync; moving the money asks for the permission and both funds in scope below
    /// <summary>The caller saves.</summary>
    public static async Task<Result> CloseAsync(
        FinanceDbContext db, IFundContext fundContext, PocketClose close, Guid employeeId, DateTime nowUtc, CancellationToken ct)
    {
        Fund pocket = await SponsorshipPockets.EnsureAsync(db, close.FundId, close.Code, close.NameAr, ct);
        await db.SaveChangesAsync(ct);

        Guid[] accountIds = await db.FinancialAccounts.Select(a => a.Id).ToArrayAsync(ct);
        await MoneyLedgerEngine.LockAccountsAsync(db, accountIds, ct);
        Guid[] fundIds = close.ToFundId is Guid to ? [pocket.Id, to] : [pocket.Id];
        await MoneyLedgerEngine.LockFundsAsync(db, fundIds, ct);
        await db.Entry(pocket).ReloadAsync(ct);

        int waiting = await FundWaiting.On(db.FinancialTransactions, [pocket.Id]).CountAsync(ct);
        if (waiting > 0)
        {
            return FinanceErrors.PocketHasWaiting(waiting);
        }

        List<FundAccountSum> parts = await FundBalances.SumsAsync(db.MoneyLedger.AsNoTracking().Where(e => e.FundId == pocket.Id), ct);
        if (parts.Sum(p => p.Amount) != 0m)
        {
            Result moved = await MoveAsync(db, fundContext, pocket, [.. parts.Where(p => p.Amount != 0m)], close, employeeId, nowUtc, ct);
            if (moved.IsFailure)
            {
                return moved;
            }
        }

        return pocket.Deactivate();
    }

    private static async Task<Result> MoveAsync(
        FinanceDbContext db, IFundContext fundContext, Fund pocket, FundAccountSum[] parts, PocketClose close, Guid employeeId, DateTime nowUtc,
        CancellationToken ct)
    {
        if (!fundContext.CanTakeFromPockets)
        {
            return FinanceErrors.PocketNotPermitted;
        }

        if (!fundContext.CanAccess(pocket.Id))
        {
            return FinanceErrors.FundNotFound;
        }

        if (close.ToFundId is not Guid targetId || string.IsNullOrWhiteSpace(close.Reason))
        {
            return FinanceErrors.PocketTargetRequired;
        }

        if (targetId == pocket.Id)
        {
            return TransactionErrors.SameFund;
        }

        Result<DocumentPlace> target = await TransactionRules.PlaceAsync(db, fundContext, targetId, ct);
        if (target.IsFailure)
        {
            return target.Error;
        }

        DateOnly today = OrganizationCalendar.ToLocalDate(new DateTimeOffset(nowUtc, TimeSpan.Zero));
        Guid[] accountIds = [.. parts.Select(p => p.AccountId)];
        if (await WholeAccount.Reconciliations(db, accountIds).AnyAsync(r => r.Status == ReconciliationStatus.Approved && r.AsOfDate >= today, ct))
        {
            return TransactionErrors.PeriodReconciled;
        }

        List<(FinancialTransaction Document, IReadOnlyList<Posting> Postings)> transfers = [];
        foreach (FundAccountSum part in parts.OrderBy(p => p.AccountId))
        {
            // A pocket may be below zero on one account while its total isn't: that part comes back to it.
            (Guid from, FundKind kind, Guid into) = part.Amount > 0
                ? (pocket.Id, pocket.Kind, targetId)
                : (targetId, target.Value!.FundKind, pocket.Id);
            string number = await DocumentNumbering.NextAsync(db, "ftr", "FTR", ct);
            Result<FinancialTransaction> made = FinancialTransaction.NewFundTransfer(
                number, today, Math.Abs(part.Amount), part.AccountId, from, kind, into, pocket.Code,
                $"إغلاق البرنامج: {close.Reason.Trim()}", employeeId, TransactionSource.Sponsorships).AddTo(db.FinancialTransactions);
            Result posted = made.IsFailure ? made : made.Value!.Submit(employeeId, nowUtc);
            posted = posted.IsFailure ? posted : made.Value!.Approve(employeeId, nowUtc);
            if (posted.IsFailure)
            {
                return posted;
            }

            transfers.Add((made.Value!, TransactionPostings.For(made.Value!, null)));
        }

        // One post for all of them: only what the two funds are left with counts, not a step on the way there.
        Result result = await MoneyLedgerEngine.PostAsync(db, [.. transfers.SelectMany(t => t.Postings)], employeeId, nowUtc, ct);
        if (result.IsFailure)
        {
            return result;
        }

        PartyAccountRef association = await PartyAccounts.EnsureAsync(
            db, PartyType.Association, null, await PartyAccounts.GeneralFundIdAsync(db, ct), nowUtc, ct);
        foreach ((FinancialTransaction document, IReadOnlyList<Posting> postings) in transfers)
        {
            PartyLedgerWriter.Stage(db, new PartyPlan([], association.Id), postings, document, employeeId, nowUtc);
        }

        return Result.Success();
    }
#pragma warning restore AMS0002
}
