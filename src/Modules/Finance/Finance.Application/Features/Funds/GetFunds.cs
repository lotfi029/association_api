using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Funds;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Funds;

/// <summary>Finance.Funds.View. The funds in scope (D-FIN-19), each with its balance - the sum of its own movements,
/// split into cash and bank (<see cref="FundBalances"/>) - and what waits to post on it (<see cref="FundWaiting"/>). Four
/// set-based queries, never one per fund.</summary>
internal sealed class GetFundsHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetFundsQuery, IReadOnlyList<FundSummary>>
{
    public async Task<Result<IReadOnlyList<FundSummary>>> HandleAsync(GetFundsQuery query, CancellationToken ct = default)
    {
        List<Fund> funds = await db.Funds.AsNoTracking().ApplyFundScope(fundContext)
            .Where(f => query.IncludeInactive || f.IsActive)
            .OrderBy(f => f.Kind).ThenBy(f => f.Code)
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<FundSummary>>(await FundSummaries.OfAsync(db, fundContext, funds, ct));
    }
}

/// <summary>Finance.Funds.View. One fund in scope, else 404.</summary>
internal sealed class GetFundHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetFundQuery, FundSummary>
{
    public async Task<Result<FundSummary>> HandleAsync(GetFundQuery query, CancellationToken ct = default)
    {
        Fund? fund = await db.Funds.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(f => f.Id == query.Id, ct);
        if (fund is null)
        {
            return Result.Failure<FundSummary>(FinanceErrors.FundNotFound);
        }

        return Result.Success((await FundSummaries.OfAsync(db, fundContext, [fund], ct))[0]);
    }
}

/// <summary>The funds with their balance, cash and bank apart (<see cref="FundBalances"/>), and what waits to post on them
/// (<see cref="FundWaiting"/>). <c>AccountCount</c> is the accounts that belong to the fund today, not every account its money
/// is on.</summary>
internal static class FundSummaries
{
    public static async Task<IReadOnlyList<FundSummary>> OfAsync(
        FinanceDbContext db, IFundContext fundContext, IReadOnlyList<Fund> funds, CancellationToken ct)
    {
        Guid[] ids = [.. funds.Select(f => f.Id)];
        List<FundAccountPart> parts = await FundBalances.PartsAsync(
            db,
            db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext).Where(e => ids.Contains(e.FundId)),
            db.FinancialAccounts.ApplyFundScope(fundContext).Where(a => ids.Contains(a.FundId)), ct);
        Dictionary<Guid, FundWaitingSum> waiting = await FundWaiting.SumsAsync(
            db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext), ids, ct);

        return [.. funds.Select(f =>
        {
            decimal cash = parts.Where(p => p.FundId == f.Id && p.Account.Type == AccountType.Cash).Sum(p => p.Amount);
            decimal bank = parts.Where(p => p.FundId == f.Id && p.Account.Type == AccountType.Bank).Sum(p => p.Amount);
            int count = parts.Count(p => p.FundId == f.Id && p.Account.FundId == f.Id);
            FundWaitingSum? waits = waiting.GetValueOrDefault(f.Id);
            return new FundSummary(
                f.Id, f.Code, f.NameAr, f.Kind.ToString(), f.IsSystem, f.IsActive, f.Notes, cash + bank, cash, bank, count,
                waits?.In ?? 0m, waits?.Out ?? 0m, waits?.Count ?? 0,
                f.AllowNegative, f.ServesModule?.ToString(), f.ParentFundId);
        })];
    }
}
