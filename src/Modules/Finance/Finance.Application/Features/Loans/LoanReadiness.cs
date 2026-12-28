using BuildingBlocks.Messaging;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Loans;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Loans;

/// <summary>
/// Finance.Loans.View. LOAN-DELIVERY (review §2.1, W-1/W-3): read-only, adds no business rule. It tells the web "no access
/// to the loan fund" apart from "there is no account yet", and gives the money a payout could draw. The fund is
/// <see cref="LoanRules.LoanFundAsync"/>'s; the scope is <see cref="FundScopeGuard.EnsureFundInScopeAsync"/>'s; the
/// available money is the fund's own balance; <c>LargestAccountAvailable</c> is the most one account can pay out: its balance minus
/// <see cref="TransactionRules.PendingOutflowAsync"/>, as the payout request checks it.
/// </summary>
internal sealed class GetLoanReadinessHandler(FinanceDbContext db, IFundContext fundContext) : IQueryHandler<GetLoanReadinessQuery, LoanReadiness>
{
    public async Task<Result<LoanReadiness>> HandleAsync(GetLoanReadinessQuery query, CancellationToken ct = default)
    {
        Result<Guid> fund = await LoanRules.LoanFundAsync(db, ct);
        Guid? loanFundId = fund.IsSuccess ? fund.Value : null;
        bool inScope = loanFundId is Guid id && (await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, id, ct)).IsSuccess;

        int activeAccounts = 0;
        decimal? available = null;
        decimal? largest = null;
        if (inScope)
        {
            var accounts = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
                .Where(a => a.IsActive)
                .OrderBy(a => a.Number)
                .Select(a => new { a.Id, a.Balance })
                .ToListAsync(ct);

            available = (await FundBalances.TotalsAsync(
                db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext).Where(e => e.FundId == loanFundId!.Value), ct)).GetValueOrDefault(loanFundId!.Value);
            largest = 0m;
            foreach (var account in accounts)
            {
                decimal free = account.Balance - await TransactionRules.PendingOutflowAsync(db, account.Id, Guid.Empty, ct);
                largest = activeAccounts == 0 ? free : Math.Max(largest.Value, free);
                activeAccounts++;
            }
        }

        int products = await db.LoanProducts.CountAsync(p => p.IsActive, ct);
        int projects = await db.LoanProjects.CountAsync(p => p.IsActive, ct);
        int centers = await db.LoanCenters.CountAsync(c => c.IsActive && db.LoanVillages.Any(v => v.CenterId == c.Id && v.IsActive), ct);

        return Result.Success(new LoanReadiness(loanFundId, inScope, activeAccounts, available, largest, products, centers, projects));
    }
}
