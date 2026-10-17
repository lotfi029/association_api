using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Finance.Domain.Enums;
using Finance.Domain.Sponsorships;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Sponsorships;

internal sealed class GetSponsorshipDashboardValidator : AbstractValidator<GetSponsorshipDashboardQuery>
{
    public GetSponsorshipDashboardValidator() => this.ApplyDateRangeRules(q => q.From, q => q.To);
}

/// <summary>
/// Finance.Sponsorships.View - BS-A9 (owner decisions D2, D3, D4, D6; replaces BS-A5's preset cards). Fund-scoped; <c>fundId</c>
/// narrows to one fund (404 out of scope). The definitions live in one place each:
/// <list type="bullet">
/// <item>range (default 1 January of this year → today, at most 120 months, P4): <see cref="SponsorshipRanges"/>;</item>
/// <item>paid out / collected, in the range and for last month: <see cref="SponsorshipMoney"/>;</item>
/// <item>this month, the arrears from earlier months and the sponsors' table: <see cref="SponsorDueBuilder"/> - the sponsors
/// shown are the first 20 of report R-S2's default list (those who owe, by total due).</item>
/// </list>
/// A fixed number of queries whatever the data size (the fund guard with <c>fundId</c>; four for the money; one grouped
/// month query, the late rule's three, the last-payment query; one Suppliers directory call).
/// </summary>
internal sealed class GetSponsorshipDashboardHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ISupplierDirectory suppliers)
    : IQueryHandler<GetSponsorshipDashboardQuery, SponsorshipDashboard>
{
    public const int SponsorsShown = 20;

    public async Task<Result<SponsorshipDashboard>> HandleAsync(GetSponsorshipDashboardQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<DateRange> range = SponsorshipRanges.Resolve(query.From, query.To, today);
        if (range.IsFailure)
        {
            return Result.Failure<SponsorshipDashboard>(range.Error);
        }

        if (query.FundId is Guid fundId)
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<SponsorshipDashboard>(scope.Error);
            }
        }

        DateOnly monthStart = SponsorshipRanges.MonthStart(today);
        DateOnly lastStart = monthStart.AddMonths(-1);
        DateOnly lastEnd = monthStart.AddDays(-1);
        DateRange r = range.Value!;
        DateOnly from = r.From < lastStart ? r.From : lastStart;
        DateOnly to = r.To > lastEnd ? r.To : lastEnd;
        SponsorshipMoney money = await SponsorshipMoney.LoadAsync(db, fundContext, query.FundId, from, to, ct);
        SponsorDueResult due = await SponsorDueBuilder.BuildAsync(db, fundContext, suppliers, query.FundId, monthStart, today, ct);

        List<SponsorDueRow> owing = [.. due.Rows.Where(x => x.TotalDue > 0)];
        return Result.Success(new SponsorshipDashboard(
            r,
            money.PaidOut(r.From, r.To),
            money.Collected(r.From, r.To),
            new MonthMoney(lastStart, lastEnd, money.PaidOut(lastStart, lastEnd), money.Collected(lastStart, lastEnd)),
            new CurrentMonthFigures(monthStart, SponsorshipRanges.MonthEnd(today), due.Required, due.Collected, due.Required - due.Collected, due.Sponsorships, due.Sponsors),
            due.LateEarlier,
            [.. owing.Take(SponsorsShown).Select(x => x with { Email = null })],
            owing.Count));
    }
}
