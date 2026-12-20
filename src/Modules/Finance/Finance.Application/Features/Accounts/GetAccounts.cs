using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Accounts;
using Finance.Domain.Accounts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Accounts;

/// <summary>Finance.Accounts.View. The accounts of the funds in scope (D-FIN-19), optionally one fund / one type /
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

        var rows = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => query.FundId == null || a.FundId == query.FundId)
            .Where(a => type == null || a.Type == type)
            .Where(a => !query.ActiveOnly || a.IsActive)
            .Join(db.Funds, a => a.FundId, f => f.Id, (a, f) => new { a, f.NameAr, f.Kind })
            .OrderBy(x => x.Kind).ThenBy(x => x.a.Number)
            .ToListAsync(ct);

        Guid[] ids = [.. rows.Select(x => x.a.Id)];
        Dictionary<Guid, DateOnly> reconciled = await AccountFigures.LastReconciledAsync(db, fundContext, ids, ct);
        Dictionary<Guid, (decimal In, decimal Out)> pending = await AccountFigures.PendingAsync(db, fundContext, ids, ct);
        return Result.Success<IReadOnlyList<AccountSummary>>([.. rows.Select(x =>
        {
            (decimal pendingIn, decimal pendingOut) = pending.GetValueOrDefault(x.a.Id);
            return new AccountSummary(
                x.a.Id, x.a.Number, x.a.NameAr, x.a.Type.ToString(), x.a.FundId, x.NameAr, x.a.BankName, x.a.AccountNumber, x.a.Balance, x.a.IsActive,
                reconciled.TryGetValue(x.a.Id, out DateOnly asOf) ? asOf : null, pendingIn, pendingOut);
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
        Dictionary<Guid, DateOnly> reconciled = await AccountFigures.LastReconciledAsync(db, fundContext, [a.Id], ct);
        (decimal pendingIn, decimal pendingOut) = (await AccountFigures.PendingAsync(db, fundContext, [a.Id], ct)).GetValueOrDefault(a.Id);
        return Result.Success(new AccountDetail(
            a.Id, a.Number, a.NameAr, a.Type.ToString(), a.FundId, row.NameAr, a.BankName, a.BankBranch, a.AccountNumber, a.Iban,
            a.CustodianEmployeeId, custodian, a.OpeningBalance, a.OpeningDate, a.Balance, a.Notes, a.IsActive, hasMovements, a.CreatedAtUtc,
            reconciled.TryGetValue(a.Id, out DateOnly asOf) ? asOf : null, pendingIn, pendingOut));
    }
}
