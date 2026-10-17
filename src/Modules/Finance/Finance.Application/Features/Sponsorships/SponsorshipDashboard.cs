using BuildingBlocks;
using BuildingBlocks.Messaging;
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

namespace Finance.Application.Features.Sponsorships;

internal sealed class GetSponsorshipDashboardValidator : AbstractValidator<GetSponsorshipDashboardQuery>
{
    public GetSponsorshipDashboardValidator() =>
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("تاريخ البداية يجب أن يسبق تاريخ النهاية أو يساويه.");
}

/// <summary>
/// Finance.Sponsorships.View - BS-A5 (change #5, A7, R10). Fund-scoped: every figure counts only documents and sponsorships in
/// the caller's funds; <c>fundId</c> narrows to one fund (404 when out of scope). With no range the totals are all-time.
/// <list type="bullet">
/// <item><c>totalCollected</c>: Σ approved incomes carrying a sponsorship, minus Σ approved reversals of such incomes - each by
/// its own document date in the range.</item>
/// <item><c>totalPaidOut</c> (the owner's definition, recorded in PROGRESS): Σ approved expenses whose payee beneficiary has at
/// least one non-Draft sponsorship (any fund, any status but Draft), minus their approved reversals, any category. No
/// expense carries a sponsorship id (BS-A0 §5), so the link is the payee.</item>
/// <item><c>currentPeriods</c>: per preset present among the Active sponsorships in scope - the open installments whose period
/// contains today: Σ expected (required) and Σ paid (collected). Not affected by the range.</item>
/// </list>
/// An empty scope gives zeros and an empty list, not an error. A fixed number of queries whatever the data size.
/// </summary>
internal sealed class GetSponsorshipDashboardHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider)
    : IQueryHandler<GetSponsorshipDashboardQuery, SponsorshipDashboard>
{
    private static readonly Dictionary<SponsorshipPreset, string> Labels = new()
    {
        [SponsorshipPreset.Weekly] = "هذا الأسبوع",
        [SponsorshipPreset.Monthly] = "هذا الشهر",
        [SponsorshipPreset.Quarterly] = "هذا الربع",
        [SponsorshipPreset.SemiAnnual] = "هذا النصف",
        [SponsorshipPreset.Yearly] = "هذه السنة",
        [SponsorshipPreset.Custom] = "الدورة الحالية",
    };

    public async Task<Result<SponsorshipDashboard>> HandleAsync(GetSponsorshipDashboardQuery query, CancellationToken ct = default)
    {
        if (query.FundId is Guid fundId)
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<SponsorshipDashboard>(scope.Error);
            }
        }

        IQueryable<FinancialTransaction> all = db.FinancialTransactions.AsNoTracking();
        IQueryable<FinancialTransaction> approved = all.ApplyFundScope(fundContext).Where(t => t.Status == TransactionStatus.Approved);
        if (query.FundId is Guid f)
        {
            approved = approved.Where(t => t.FundId == f);
        }

        if (query.From is DateOnly from)
        {
            approved = approved.Where(t => t.Date >= from);
        }

        if (query.To is DateOnly to)
        {
            approved = approved.Where(t => t.Date <= to);
        }

        IQueryable<Guid> sponsored = db.Sponsorships.AsNoTracking().Where(s => s.Status != SponsorshipStatus.Draft).Select(s => s.BeneficiaryId);

        decimal collected = await approved.Where(t => t.Type == TransactionType.Income && t.SponsorshipId != null).SumAsync(t => t.Amount, ct);
        decimal collectedReversed = await approved
            .Where(t => t.Type == TransactionType.Reversal
                && all.Any(o => o.Id == t.ReversesTransactionId && o.Type == TransactionType.Income && o.SponsorshipId != null))
            .SumAsync(t => t.Amount, ct);
        decimal paidOut = await approved
            .Where(t => t.Type == TransactionType.Expense && t.PayeeBeneficiaryId != null && sponsored.Contains(t.PayeeBeneficiaryId.Value))
            .SumAsync(t => t.Amount, ct);
        decimal paidOutReversed = await approved
            .Where(t => t.Type == TransactionType.Reversal
                && all.Any(o => o.Id == t.ReversesTransactionId && o.Type == TransactionType.Expense && o.PayeeBeneficiaryId != null
                    && sponsored.Contains(o.PayeeBeneficiaryId.Value)))
            .SumAsync(t => t.Amount, ct);

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        IQueryable<Sponsorship> active = db.Sponsorships.AsNoTracking().ApplyFundScope(fundContext).Where(s => s.Status == SponsorshipStatus.Active);
        if (query.FundId is Guid af)
        {
            active = active.Where(s => s.FundId == af);
        }

        var sponsorships = await active.Select(s => new { s.Id, s.Preset }).ToListAsync(ct);
        Guid[] ids = [.. sponsorships.Select(s => s.Id)];
        var current = await db.SponsorshipInstallments.AsNoTracking()
            .Where(i => ids.Contains(i.SponsorshipId) && i.State == InstallmentState.Open && i.PeriodStart <= today && i.PeriodEnd >= today)
            .Select(i => new { i.SponsorshipId, i.PeriodStart, i.PeriodEnd, i.ExpectedAmount, i.PaidAmount })
            .ToListAsync(ct);
        var presetOf = sponsorships.ToDictionary(s => s.Id, s => s.Preset);

        List<SponsorshipPeriodCard> cards = [.. sponsorships
            .GroupBy(s => s.Preset)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var rows = current.Where(i => presetOf[i.SponsorshipId] == g.Key).ToList();
                decimal required = rows.Sum(i => i.ExpectedAmount);
                decimal paid = rows.Sum(i => i.PaidAmount);
                return new SponsorshipPeriodCard(
                    g.Key.ToString(), Labels[g.Key], rows.Count == 0 ? null : rows.Min(i => i.PeriodStart), rows.Count == 0 ? null : rows.Max(i => i.PeriodEnd),
                    g.Count(), required, paid, required - paid);
            })];

        return Result.Success(new SponsorshipDashboard(collected - collectedReversed, paidOut - paidOutReversed, cards));
    }
}
