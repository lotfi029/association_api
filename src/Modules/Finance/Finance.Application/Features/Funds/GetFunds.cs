using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Funds;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Funds;

/// <summary>Finance.Funds.View. The funds in scope (D-FIN-19), each with its balance - D-FIN-9: the sum of its accounts'
/// cached balances, split into cash and bank. Two set-based queries, never one per fund.</summary>
internal sealed class GetFundsHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetFundsQuery, IReadOnlyList<FundSummary>>
{
    public async Task<Result<IReadOnlyList<FundSummary>>> HandleAsync(GetFundsQuery query, CancellationToken ct = default)
    {
        List<Fund> funds = await db.Funds.AsNoTracking().ApplyFundScope(fundContext)
            .Where(f => query.IncludeInactive || f.IsActive)
            .OrderBy(f => f.Kind).ThenBy(f => f.Code)
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<FundSummary>>(await FundBalances.SummarizeAsync(db, fundContext, funds, ct));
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

        return Result.Success((await FundBalances.SummarizeAsync(db, fundContext, [fund], ct))[0]);
    }
}

/// <summary>The fund balance rule, in one place: the sum of the fund's accounts' balances, cash and bank apart.</summary>
internal static class FundBalances
{
    public static async Task<IReadOnlyList<FundSummary>> SummarizeAsync(
        FinanceDbContext db, IFundContext fundContext, IReadOnlyList<Fund> funds, CancellationToken ct)
    {
        Guid[] ids = [.. funds.Select(f => f.Id)];
        var sums = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => ids.Contains(a.FundId))
            .GroupBy(a => new { a.FundId, a.Type })
            .Select(g => new { g.Key.FundId, g.Key.Type, Balance = g.Sum(a => a.Balance), Count = g.Count() })
            .ToListAsync(ct);

        return [.. funds.Select(f =>
        {
            decimal cash = sums.Where(s => s.FundId == f.Id && s.Type == AccountType.Cash).Sum(s => s.Balance);
            decimal bank = sums.Where(s => s.FundId == f.Id && s.Type == AccountType.Bank).Sum(s => s.Balance);
            int count = sums.Where(s => s.FundId == f.Id).Sum(s => s.Count);
            return new FundSummary(f.Id, f.Code, f.NameAr, f.NameEn, f.Kind.ToString(), f.IsSystem, f.IsActive, f.Notes, cash + bank, cash, bank, count);
        })];
    }
}
