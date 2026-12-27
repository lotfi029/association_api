using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Loans;
using Finance.Contracts;
using Finance.Contracts.Reports;
using Finance.Domain.Entries;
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
/// date, of which «قروض قائمة عند البدء» is shown on its own - <see cref="LoanBalances.OpeningAsync"/>);</item>
/// <item>owed to us / we owe = each approved entry's open amount as of the date: its amount less the settlements and the
/// forgiveness dated ≤ as-of, each counted until its reversal's date; an entry reversed by then is gone.</item>
/// </list>
/// Net = cash + loans + owed to us − we owe. RAP (2026-12): fixed assets were removed, so the report has no assets figure.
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

        // Open amounts.
        (Dictionary<Guid, decimal> owedToUs, Dictionary<Guid, decimal> weOwe) = await OpenAmountsAsync(asOf, ct);

        var rows = funds
            .Select(f =>
            {
                decimal c = f.With.Sum(id => cash.GetValueOrDefault(id));
                decimal l = f.With.Sum(id => loans.GetValueOrDefault(id));
                decimal o = f.With.Sum(id => owedToUs.GetValueOrDefault(id));
                decimal w = f.With.Sum(id => weOwe.GetValueOrDefault(id));
                return new PositionFundRow(f.Id, f.NameAr, f.Kind.ToString(), c, l, o, w, c + l + o - w,
                    f.With.Sum(id => openingLoans.GetValueOrDefault(id)), f.ParentId);
            })
            .Where(r => funds.First(f => f.Id == r.FundId).IsActive || r.Cash != 0 || r.Loans != 0 || r.OwedToUs != 0 || r.WeOwe != 0)
            .ToList();
        var whole = rows.Where(r => r.ParentFundId is null).ToList();
        return Result.Success(new PositionReport(
            asOf, rows, whole.Sum(r => r.Cash), whole.Sum(r => r.Loans), whole.Sum(r => r.OwedToUs), whole.Sum(r => r.WeOwe),
            whole.Sum(r => r.Net), whole.Sum(r => r.OpeningLoans)));
    }

    private async Task<(Dictionary<Guid, decimal> OwedToUs, Dictionary<Guid, decimal> WeOwe)> OpenAmountsAsync(DateOnly asOf, CancellationToken ct)
    {
        // Entries that carry an open amount, dated by as-of, approved now or reversed since.
        var entries = await db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => e.ReversalOfId == null && e.Date <= asOf && (e.FromPlace == EntryPlace.WeOwe || e.ToPlace == EntryPlace.OwedToUs)
                && (e.Status == EntryStatus.Approved || e.Status == EntryStatus.Reversed))
            .Select(e => new
            {
                e.Id,
                e.FundId,
                e.Amount,
                e.Status,
                OwedToUs = e.ToPlace == EntryPlace.OwedToUs,
                MirrorDate = db.SimpleEntries.Where(m => m.Id == e.ReversedByEntryId).Select(m => (DateOnly?)m.Date).FirstOrDefault(),
                PayrollReversedAt = db.PayrollPostings.Where(p => p.Id == e.PayrollPostingId).Select(p => p.ReversedAtUtc).FirstOrDefault(),
            })
            .ToListAsync(ct);
        Guid[] ids = [.. entries.Select(e => e.Id)];

        // Settlements dated by as-of and not reversed by then.
        Dictionary<Guid, decimal> settlements = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.SettlesEntryId != null && ids.Contains(t.SettlesEntryId.Value) && t.ReversesTransactionId == null
                && t.Status == TransactionStatus.Approved && t.Date <= asOf
                && (t.ReversedByTransactionId == null
                    || !db.FinancialTransactions.Any(r => r.Id == t.ReversedByTransactionId && r.Status == TransactionStatus.Approved && r.Date <= asOf)))
            .GroupBy(t => t.SettlesEntryId!.Value).Select(g => new { g.Key, Sum = g.Sum(t => t.Amount) })
            .ToDictionaryAsync(g => g.Key, g => g.Sum, ct);

        // Forgiveness (E5 of an OwedToUs entry) dated by as-of and not reversed by then.
        Dictionary<Guid, decimal> forgiven = await db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => e.SourceEntryId != null && ids.Contains(e.SourceEntryId.Value) && e.ReversalOfId == null && e.Date <= asOf
                && (e.Status == EntryStatus.Approved
                    || e.Status == EntryStatus.Reversed && !db.SimpleEntries.Any(m => m.Id == e.ReversedByEntryId && m.Date <= asOf)))
            .GroupBy(e => e.SourceEntryId!.Value).Select(g => new { g.Key, Sum = g.Sum(e => e.Amount) })
            .ToDictionaryAsync(g => g.Key, g => g.Sum, ct);

        var owedToUs = new Dictionary<Guid, decimal>();
        var weOwe = new Dictionary<Guid, decimal>();
        foreach (var e in entries)
        {
            if (e.Status == EntryStatus.Reversed)
            {
                DateOnly? reversedOn = e.MirrorDate ?? (e.PayrollReversedAt is DateTime at ? OrganizationCalendar.ToLocalDate(new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc))) : null);
                if (reversedOn is null || reversedOn <= asOf)
                {
                    continue;
                }
            }

            decimal open = e.Amount - settlements.GetValueOrDefault(e.Id) - forgiven.GetValueOrDefault(e.Id);
            Dictionary<Guid, decimal> side = e.OwedToUs ? owedToUs : weOwe;
            side[e.FundId] = side.GetValueOrDefault(e.FundId) + open;
        }

        return (owedToUs, weOwe);
    }
}
