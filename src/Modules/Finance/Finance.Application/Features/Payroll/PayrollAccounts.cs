using BuildingBlocks.Messaging;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Payroll;
using Finance.Domain.Errors;
using Finance.Domain.Payroll;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Payroll;

/// <summary>
/// Finance.Payroll.Post. R2-FIX-1 (A-5): for the posting step (rule A1, one account per paying fund) - each fund of the
/// sheet's lines that is in the caller's scope, its net, and its active accounts with the balance less the pending
/// outflow (<see cref="TransactionRules.PendingOutflowAsync"/>, the reservation the post re-checks). No Accounts.View needed.
/// 404 <c>Payroll.NotFound</c> for a sheet outside scope.
/// </summary>
internal sealed class GetPayrollAccountsHandler(FinanceDbContext db, IFundContext fundContext)
    : IQueryHandler<GetPayrollAccountsQuery, IReadOnlyList<PayrollFundAccounts>>
{
    public async Task<Result<IReadOnlyList<PayrollFundAccounts>>> HandleAsync(GetPayrollAccountsQuery query, CancellationToken ct = default)
    {
        PayrollPosting? posting = await PayrollRules.LoadAsync(db, fundContext, query.Id, ct);
        if (posting is null)
        {
            return Result.Failure<IReadOnlyList<PayrollFundAccounts>>(PayrollErrors.NotFound);
        }

        var funds = await db.PayrollPostingLines.AsNoTracking().ApplyFundScope(fundContext)
            .Where(l => l.PostingId == posting.Id)
            .GroupBy(l => l.FundId)
            .Select(g => new { FundId = g.Key, Net = g.Sum(l => l.Net) })
            .ToListAsync(ct);
        Guid[] fundIds = [.. funds.Select(f => f.FundId)];
        Dictionary<Guid, string> names = await db.Funds.AsNoTracking().ApplyFundScope(fundContext)
            .Where(f => fundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);
        var accounts = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => fundIds.Contains(a.FundId) && a.IsActive)
            .OrderBy(a => a.Number)
            .Select(a => new { a.Id, a.NameAr, a.Type, a.FundId, a.Balance })
            .ToListAsync(ct);

        var options = new List<(Guid FundId, PayrollAccountOption Option)>();
        foreach (var a in accounts)
        {
            decimal reserved = await TransactionRules.PendingOutflowAsync(db, a.Id, Guid.Empty, ct);
            options.Add((a.FundId, new PayrollAccountOption(a.Id, a.NameAr, a.Type.ToString(), a.Balance, a.Balance - reserved)));
        }

        return Result.Success<IReadOnlyList<PayrollFundAccounts>>([.. funds
            .Where(f => names.ContainsKey(f.FundId))
            .OrderBy(f => names[f.FundId], StringComparer.Ordinal)
            .Select(f => new PayrollFundAccounts(f.FundId, names[f.FundId], f.Net, [.. options.Where(o => o.FundId == f.FundId).Select(o => o.Option)]))]);
    }
}
