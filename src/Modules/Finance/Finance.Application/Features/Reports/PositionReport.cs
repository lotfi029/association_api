using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Loans;
using Finance.Contracts;
using Finance.Contracts.Reports;
using Finance.Domain.Enums;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Reports;

internal sealed class GetPositionValidator : AbstractValidator<GetPositionQuery>
{
    public GetPositionValidator() =>
        RuleFor(q => q.AsOf).Must(d => d is null || d.Value.Year is >= 2000 and <= 2100).WithMessage("التاريخ بين 2000 و 2100.");
}

/// <summary>
/// Finance.Reports.View. Rev. 2 §3.7 «ما نملكه وما علينا», per fund in the caller's scope and in total, as of a date
/// (D-15; default today):
/// <list type="bullet">
/// <item>cash = Σ ledger rows dated ≤ as-of (ties to the v1 balances today);</item>
/// <item>loans = what borrowers owe as of the date (<see cref="LoanBalances.OutstandingAsync"/>: payouts, collections and
/// write-offs by their own dates, each counted until its reversal's date; R2-FIX-1: the opening loans from their as-of
/// date, of which «قروض قائمة عند البدء» is shown on its own - <see cref="LoanBalances.OpeningAsync"/>).</item>
/// </list>
/// Net = cash + loans.
/// A fixed number of queries whatever the data size.
/// </summary>
internal sealed class GetPositionHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider) : IQueryHandler<GetPositionQuery, PositionReport>
{
    public async Task<Result<PositionReport>> HandleAsync(GetPositionQuery query, CancellationToken ct = default)
    {
        DateOnly asOf = query.AsOf ?? OrganizationCalendar.Today(timeProvider);
        List<FundLine> funds = await FundTree.ListAsync(
            db.Funds.AsNoTracking().ApplyFundScope(fundContext).OrderBy(f => f.Kind).ThenBy(f => f.NameAr).ThenBy(f => f.Id), ct);

        // Cash.
        Dictionary<Guid, decimal> cash = await FundBalances.TotalsAsync(
            db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext).Where(l => l.Date <= asOf), ct);

        // Loans - only funds that hold loans (the loan fund).
        List<Guid> loanFunds = await db.Loans.AsNoTracking().ApplyFundScope(fundContext).Select(l => l.FundId).Distinct().ToListAsync(ct);
        var loans = new Dictionary<Guid, decimal>();
        var openingLoans = new Dictionary<Guid, decimal>();
        foreach (Guid fundId in loanFunds)
        {
            loans[fundId] = await LoanBalances.OutstandingAsync(db, fundContext, asOf, fundId, ct);
            openingLoans[fundId] = await LoanBalances.OpeningAsync(db, fundContext, asOf, fundId, ct);
        }

        var rows = funds
            .Select(f =>
            {
                decimal c = f.With.Sum(id => cash.GetValueOrDefault(id));
                decimal l = f.With.Sum(id => loans.GetValueOrDefault(id));
                return new PositionFundRow(f.Id, f.NameAr, f.Kind.ToString(), c, l, c + l,
                    f.With.Sum(id => openingLoans.GetValueOrDefault(id)), f.ParentId);
            })
            .Where(r => funds.First(f => f.Id == r.FundId).IsActive || r.Cash != 0 || r.Loans != 0)
            .ToList();
        var whole = rows.Where(r => r.ParentFundId is null).ToList();
        return Result.Success(new PositionReport(
            asOf, rows, whole.Sum(r => r.Cash), whole.Sum(r => r.Loans),
            whole.Sum(r => r.Net), whole.Sum(r => r.OpeningLoans)));
    }
}
