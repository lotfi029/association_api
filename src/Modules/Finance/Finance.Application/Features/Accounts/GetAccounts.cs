using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Accounts;
using Finance.Domain.Accounts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Accounts;

/// <summary>Finance.Accounts.View. Every account, to whoever works in at least one fund (D-FIN-19), optionally the ones with one fund's money / one type /
/// active only. An unknown <c>type</c> filter is a 400 (the INV-FIX-4/M4 rule: an undefined enum never silently means
/// "no filter"). FRD-A3: each row also carries its last reconciliation and the pending in / out of its waiting documents
/// (<see cref="AccountFigures"/>, two queries for the whole list).</summary>
internal sealed class GetAccountsHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetAccountsQuery, IReadOnlyList<AccountSummary>>
{
    public async Task<Result<IReadOnlyList<AccountSummary>>> HandleAsync(GetAccountsQuery query, CancellationToken ct = default)
    {
        AccountType? type = null;
        if (query.Type is not null)
        {
            if (!EnumInput.TryParseDefined(query.Type, out AccountType parsed))
            {
                return Result.Failure<IReadOnlyList<AccountSummary>>(FinanceErrors.AccountTypeInvalid);
            }

            type = parsed;
        }

        Guid[]? funds = await FundPockets.WithAsync(db, query.FundId, ct);
        List<FinancialAccount> rows = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => funds == null || db.MoneyLedger.ApplyFundScope(fundContext).Any(e => e.AccountId == a.Id && funds.Contains(e.FundId)))
            .Where(a => type == null || a.Type == type)
            .Where(a => !query.ActiveOnly || a.IsActive)
            .OrderByDescending(a => a.IsMain).ThenBy(a => a.Type).ThenBy(a => a.Number)
            .ToListAsync(ct);

        Guid[] ids = [.. rows.Select(a => a.Id)];
        Dictionary<Guid, DateOnly> reconciled = await AccountFigures.LastReconciledAsync(db, ids, ct);
        Dictionary<Guid, (decimal In, decimal Out)> pending = await AccountFigures.PendingAsync(db, ids, ct);
        int checkAfterDays = await AccountChecks.DaysAsync(db, ct);
        return Result.Success<IReadOnlyList<AccountSummary>>([.. rows.Select(a =>
        {
            (decimal pendingIn, decimal pendingOut) = pending.GetValueOrDefault(a.Id);
            return new AccountSummary(
                a.Id, a.Number, a.NameAr, a.Type.ToString(), a.BankName, a.AccountNumber, a.Balance, a.IsActive,
                reconciled.TryGetValue(a.Id, out DateOnly asOf) ? asOf : null, pendingIn, pendingOut, a.IsMain, checkAfterDays);
        })]);
    }
}

/// <summary>Finance.Accounts.View. One account in scope, else 404 (never 403).</summary>
internal sealed class GetAccountHandler(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees) : IQueryHandler<GetAccountQuery, AccountDetail>
{
    public async Task<Result<AccountDetail>> HandleAsync(GetAccountQuery query, CancellationToken ct = default)
    {
        var row = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => a.Id == query.Id)
            .Join(db.Funds, a => a.FundId, f => f.Id, (a, f) => new { a, f.NameAr })
            .FirstOrDefaultAsync(ct);
        if (row is null)
        {
            return Result.Failure<AccountDetail>(FinanceErrors.AccountNotFound);
        }

        bool hasMovements = await db.MoneyLedger.AnyAsync(l => l.AccountId == query.Id && l.EntryType != LedgerEntryType.Opening, ct);
        string? custodian = null;
        if (row.a.CustodianEmployeeId is Guid custodianId)
        {
            custodian = (await employees.GetAsync([custodianId], ct)).FirstOrDefault()?.FullNameAr;
        }

        FinancialAccount a = row.a;
        Dictionary<Guid, DateOnly> reconciled = await AccountFigures.LastReconciledAsync(db, [a.Id], ct);
        (decimal pendingIn, decimal pendingOut) = (await AccountFigures.PendingAsync(db, [a.Id], ct)).GetValueOrDefault(a.Id);
        return Result.Success(new AccountDetail(
            a.Id, a.Number, a.NameAr, a.Type.ToString(), fundContext.CanAccess(a.FundId) ? a.FundId : null, AccountFunds.Name(fundContext, a.FundId, row.NameAr), a.BankName, a.BankBranch, a.AccountNumber, a.Iban,
            a.CustodianEmployeeId, custodian, a.OpeningBalance, a.OpeningDate, a.Balance, a.Notes, a.IsActive, hasMovements, a.CreatedAtUtc,
            reconciled.TryGetValue(a.Id, out DateOnly asOf) ? asOf : null, pendingIn, pendingOut, a.IsMain,
            await AccountFunds.PartsAsync(db, fundContext, a.Id, ct)));
    }
}

/// <summary>«لمن هذا المال؟»: whose money is on an account. The caller's own funds by name; the others' together, so the parts always
/// add up to the balance they see.</summary>
internal static class AccountFunds
{
    private const string Others = "صناديق أخرى";

    public static string Name(IFundContext fundContext, Guid fundId, string nameAr) => fundContext.CanAccess(fundId) ? nameAr : Others;

#pragma warning disable AMS0002 // every fund's part of ONE account the caller already scope-checked; a fund outside their scope is never named (Name)
    public static async Task<IReadOnlyList<AccountFundPart>> PartsAsync(
        FinanceDbContext db, IFundContext fundContext, Guid accountId, CancellationToken ct)
    {
        List<FundAccountSum> sums = await FundBalances.SumsAsync(db.MoneyLedger.AsNoTracking().Where(e => e.AccountId == accountId), ct);
        Guid[] own = [.. sums.Select(s => s.FundId).Where(fundContext.CanAccess)];
        var names = await db.Funds.AsNoTracking().Where(f => own.Contains(f.Id)).OrderBy(f => f.Kind).ThenBy(f => f.Code)
            .Select(f => new { f.Id, f.NameAr }).ToListAsync(ct);
        List<AccountFundPart> parts = [.. names.Select(f => new AccountFundPart(f.Id, f.NameAr, sums.Single(s => s.FundId == f.Id).Amount))
            .Where(p => p.Amount != 0)];
        decimal others = sums.Where(s => !own.Contains(s.FundId)).Sum(s => s.Amount);
        return others == 0 ? parts : [.. parts, new AccountFundPart(null, Others, others)];
    }
#pragma warning restore AMS0002
}
