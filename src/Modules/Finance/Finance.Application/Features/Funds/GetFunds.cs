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
/// (<see cref="FundWaiting"/>). <c>AccountCount</c> is the accounts its money is on. The pockets inside a fund are added up beside it,
/// whether they are asked for or not.</summary>
internal static class FundSummaries
{
    public static async Task<IReadOnlyList<FundSummary>> OfAsync(
        FinanceDbContext db, IFundContext fundContext, IReadOnlyList<Fund> funds, CancellationToken ct)
    {
        Guid[] asked = [.. funds.Select(f => f.Id)];
        var pockets = await db.Funds.AsNoTracking().ApplyFundScope(fundContext)
            .Where(f => f.ParentFundId != null && asked.Contains(f.ParentFundId.Value))
            .Select(f => new { f.Id, ParentId = f.ParentFundId!.Value, f.IsActive }).ToListAsync(ct);
        Guid[] ids = [.. asked.Union(pockets.Select(p => p.Id))];
        List<FundAccountPart> parts = await FundBalances.PartsAsync(
            db,
            db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext).Where(e => ids.Contains(e.FundId)), ct);
        Dictionary<Guid, FundWaitingSum> waiting = await FundWaiting.SumsAsync(
            db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext), ids, ct);

        decimal Part(Guid[] of, AccountType type) => parts.Where(p => of.Contains(p.FundId) && p.Account.Type == type).Sum(p => p.Amount);
        FundPocketsSum? PocketsOf(Guid fundId)
        {
            var inside = pockets.Where(p => p.ParentId == fundId).ToList();
            if (inside.Count == 0)
            {
                return null;
            }

            Guid[] of = [.. inside.Select(p => p.Id)];
            (decimal cash, decimal bank) = (Part(of, AccountType.Cash), Part(of, AccountType.Bank));
            FundWaitingSum[] waits = [.. of.Select(id => waiting.GetValueOrDefault(id)).OfType<FundWaitingSum>()];
            return new FundPocketsSum(
                inside.Count(p => p.IsActive), cash + bank, cash, bank, waits.Sum(w => w.In), waits.Sum(w => w.Out), waits.Sum(w => w.Count));
        }

        return [.. funds.Select(f =>
        {
            (decimal cash, decimal bank) = (Part([f.Id], AccountType.Cash), Part([f.Id], AccountType.Bank));
            int count = parts.Count(p => p.FundId == f.Id && p.Amount != 0m);
            FundWaitingSum? waits = waiting.GetValueOrDefault(f.Id);
            return new FundSummary(
                f.Id, f.Code, f.NameAr, f.Kind.ToString(), f.IsSystem, f.IsActive, f.Notes, cash + bank, cash, bank, count,
                waits?.In ?? 0m, waits?.Out ?? 0m, waits?.Count ?? 0,
                f.AllowNegative, f.ServesModule?.ToString(), f.ParentFundId, PocketsOf(f.Id));
        })];
    }
}
