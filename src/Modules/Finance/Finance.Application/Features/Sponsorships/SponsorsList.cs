using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Finance.Domain.Enums;
using Finance.Domain.Sponsorships;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Sponsorships;

/// <summary>
/// RD2 (redesign v2, M2/M3): «الكفلاء والمتبرعون». ONE builder (<see cref="LoadAsync"/>) and ONE filter
/// (<see cref="Matches"/>) serve the list and its facets, so a query string can never filter two ways. The donors come from
/// <see cref="ISupplierDirectory.ListDonorsAsync"/> (a few hundred rows, filtered and paged in memory); the money figures
/// from <see cref="SponsorDueBuilder"/> (the dashboard's and R-S2's definitions, fund-scoped) plus one grouped read of the
/// active sponsorships - a fixed number of queries whatever the data size. Without <c>Finance.Sponsorships.View</c> no money
/// query runs at all and every money field is null.
/// </summary>
internal static class SponsorsList
{
    public const string SupplierTypeGroup = "supplierType";
    public const string ActiveGroup = "active";
    public const string MoneyGroup = "money";
    public const string KitchenGroup = "kitchen";
    public const string Late = "late";
    public const string DueThisMonth = "dueThisMonth";
    public const string AdvanceValue = "advance";

    public static readonly string[] DonorTypes = ["DonorIndividual", "DonorOrganisation", "Government", "Other"];

    public static bool CanSeeMoney(ICurrentUser user) => user.HasPermission(FinancePermissions.Sponsorships.View);

    public static bool CanSeeKitchen(ICurrentUser user) =>
        user.HasPermission(KitchenPermissions.Meals.View) || user.HasPermission(KitchenPermissions.Production.View)
        || user.HasPermission(KitchenPermissions.Seasons.View);

    public static async Task<List<SponsorListItem>> LoadAsync(
        FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IKitchenSponsorReader kitchen, ICurrentUser user,
        TimeProvider timeProvider, Guid? fundId, CancellationToken ct, Guid? onlyId = null)
    {
        IReadOnlyList<SupplierDonorRef> donors = await suppliers.ListDonorsAsync(ct);
        if (onlyId is Guid only)
        {
            donors = [.. donors.Where(d => d.Id == only)]; // F1: one sponsor, the same shape and redaction
        }

        HashSet<Guid>? kitchenIds = CanSeeKitchen(user) ? [.. await kitchen.SponsoredSupplierIdsAsync(ct)] : null;
        if (!CanSeeMoney(user))
        {
            return [.. donors.Select(d => Row(d, null, null, null, false, kitchenIds))];
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        SponsorDueResult due = await SponsorDueBuilder.BuildAsync(db, fundContext, suppliers, fundId, SponsorshipRanges.MonthStart(today), today, ct);
        var rows = due.Rows.ToDictionary(r => r.SponsorSupplierId);
        var active = await db.Sponsorships.AsNoTracking().ApplyFundScope(fundContext)
            // RVF (H1): legacy rows only - a monthly row fills Amount/IntervalUnit too, and its figures are added below.
            .Where(s => s.Model == SponsorshipModel.Legacy && s.Status == SponsorshipStatus.Active && (fundId == null || s.FundId == fundId))
            .Select(s => new { s.SponsorSupplierId, s.Amount, s.IntervalUnit, s.IntervalCount })
            .ToListAsync(ct);
        Dictionary<Guid, (int Count, decimal Monthly)> commitments = active
            .GroupBy(s => s.SponsorSupplierId)
            .ToDictionary(g => g.Key, g => (g.Count(), Math.Round(g.Sum(s => Monthly(s.Amount, s.IntervalUnit, s.IntervalCount)), 2)));
        List<SponsorListItem> list = [.. donors.Select(d => Row(d, rows.GetValueOrDefault(d.Id), commitments.TryGetValue(d.Id, out (int, decimal) c) ? c : (0, 0m),
            due.LateSponsors, true, kitchenIds))];

        // SPM (S0 inventory): the monthly model's figures for this month are added to the legacy ones (a sponsor can hold
        // both kinds while legacy rows remain) - required/paid/remaining from the month rules, advance = his balance.
        SponsorMonth.SponsorMonthData monthly = await SponsorMonth.SponsorMonthData.LoadAsync(db, fundContext, fundId, onlyId, ct);
        DateOnly cur = SponsorMonthRules.MonthOf(today);
        return [.. list.Select(r =>
        {
            if (!monthly.SponsorIds.Contains(r.Id))
            {
                return r;
            }

            decimal req = monthly.Required(r.Id, cur);
            decimal paid = monthly.Paid(r.Id, cur);
            decimal rem = SponsorMonthRules.Remaining(req, paid);
            DateOnly? last = monthly.LastPayment(r.Id);
            decimal arrears = monthly.Arrears(r.Id, cur); // RVF: unpaid earlier months, carried forward
            bool late = SponsorMonthRules.Status(req, paid, cur, today, monthly.Grace(r.Id)) == "Late";
            return r with
            {
                ActiveSponsorships = (r.ActiveSponsorships ?? 0) + monthly.BySponsor[r.Id].Count(x => x.Status == SponsorshipStatus.Active),
                MonthlyCommitment = (r.MonthlyCommitment ?? 0) + req,
                RequiredThisMonth = (r.RequiredThisMonth ?? 0) + req,
                PaidThisMonth = (r.PaidThisMonth ?? 0) + paid,
                RemainingThisMonth = (r.RemainingThisMonth ?? 0) + rem,
                LateEarlierMonths = (r.LateEarlierMonths ?? 0) + arrears,
                TotalDue = (r.TotalDue ?? 0) + rem + arrears,
                Advance = (r.Advance ?? 0) + Math.Max(monthly.Balance(r.Id), 0m),
                LastPaymentDate = r.LastPaymentDate is DateOnly a && (last is null || a > last) ? a : last,
                IsLate = (r.IsLate ?? false) || late || arrears > 0,
            };
        })];
    }

    /// <summary>The monthly equivalent of a sponsorship's amount (a month = 365.25 ÷ 12 days, 52 ÷ 12 weeks).</summary>
    public static decimal Monthly(decimal amount, IntervalUnit unit, int count) => count <= 0 ? 0m : unit switch
    {
        IntervalUnit.Day => amount * 365.25m / 12m / count,
        IntervalUnit.Week => amount * 52m / 12m / count,
        IntervalUnit.Month => amount / count,
        IntervalUnit.Year => amount / 12m / count,
        _ => 0m,
    };

    private static SponsorListItem Row(
        SupplierDonorRef d, SponsorDueRow? r, (int Count, decimal Monthly)? c, IReadOnlySet<Guid>? late, bool money, HashSet<Guid>? kitchenIds) =>
        new(d.Id, d.NameAr, d.SupplierType, d.Phone, d.Email, d.ContactPerson, d.IsActive, d.CreatedAtUtc,
            money ? c?.Count ?? 0 : null, money ? c?.Monthly ?? 0m : null,
            money ? r?.RequiredThisMonth ?? 0m : null, money ? r?.PaidThisMonth ?? 0m : null, money ? r?.RemainingThisMonth ?? 0m : null,
            money ? r?.LateEarlierMonths ?? 0m : null, money ? r?.TotalDue ?? 0m : null, money ? r?.Advance ?? 0m : null,
            money ? r?.LastPaymentDate : null, money ? late?.Contains(d.Id) ?? false : null,
            kitchenIds?.Contains(d.Id), d.Address, d.TaxNumber, d.Notes); // SPM (F1): the sponsor dialog edits from this one row

    /// <summary>THE filter of the list and its facets; <paramref name="except"/> leaves out one group's own filter.</summary>
    public static bool Matches(SponsorListItem s, GetSponsorsQuery q, string? except = null)
    {
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            string term = q.Search.Trim();
            bool hit = s.NameAr.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (s.Phone?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                || (s.ContactPerson?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false);
            if (!hit)
            {
                return false;
            }
        }

        if (except != SupplierTypeGroup && q.Types is { Count: > 0 } types && !types.Contains(s.SupplierType))
        {
            return false;
        }

        if (except != ActiveGroup && q.Active is { Count: 1 } active && active[0] == "active" != s.IsActive)
        {
            return false;
        }

        if (except != MoneyGroup && q.Money is { Count: > 0 } money && s.TotalDue is not null
            && !(money.Contains(Late) && s.IsLate == true
                || money.Contains(DueThisMonth) && s.RemainingThisMonth > 0
                || money.Contains(AdvanceValue) && s.Advance > 0))
        {
            return false;
        }

        return except == KitchenGroup || q.Kitchen is not { Count: > 0 } || s.SponsorsKitchen is null || s.SponsorsKitchen == true;
    }

    public static IEnumerable<SponsorListItem> Sorted(IEnumerable<SponsorListItem> rows) =>
        rows.OrderByDescending(s => s.TotalDue ?? 0m).ThenBy(s => s.NameAr).ThenBy(s => s.Id);
}

internal sealed class GetSponsorsValidator : AbstractValidator<GetSponsorsQuery>
{
    public GetSponsorsValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        RuleFor(q => q.Types).Must(v => v is null || v.All(t => SponsorsList.DonorTypes.Contains(t))).WithMessage("نوع الكافل غير معروف.");
        RuleFor(q => q.Active).Must(v => v is null || v.All(t => t is "active" or "inactive")).WithMessage("الحالة: active أو inactive.");
        RuleFor(q => q.Money).Must(v => v is null || v.All(t => t is SponsorsList.Late or SponsorsList.DueThisMonth or SponsorsList.AdvanceValue))
            .WithMessage("المستحقات: late أو dueThisMonth أو advance.");
        RuleFor(q => q.Kitchen).Must(v => v is null || v.All(t => t == "yes")).WithMessage("رعاية المطبخ: yes.");
    }
}

internal sealed class GetSponsorFacetsValidator : AbstractValidator<GetSponsorFacetsQuery>
{
    public GetSponsorFacetsValidator() => RuleFor(q => q.Filter).SetValidator(new GetSponsorsValidator());
}

/// <summary>RD2 (M2): <c>GET /api/finance/sponsors</c> - gated <c>Suppliers.View</c> OR <c>Finance.Sponsorships.View</c>.</summary>
internal sealed class GetSponsorsHandler(
    FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IKitchenSponsorReader kitchen, ICurrentUser user,
    TimeProvider timeProvider) : IQueryHandler<GetSponsorsQuery, IReadOnlyList<SponsorListItem>>
{
    public async Task<Result<IReadOnlyList<SponsorListItem>>> HandleAsync(GetSponsorsQuery query, CancellationToken ct = default)
    {
        if (query.FundId is Guid fundId && SponsorsList.CanSeeMoney(user))
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<IReadOnlyList<SponsorListItem>>(scope.Error);
            }
        }

        List<SponsorListItem> all = await SponsorsList.LoadAsync(db, fundContext, suppliers, kitchen, user, timeProvider, query.FundId, ct);
        List<SponsorListItem> rows = [.. SponsorsList.Sorted(all.Where(s => SponsorsList.Matches(s, query)))];
        return Result.Success<IReadOnlyList<SponsorListItem>>(rows.ToPagedList(query.Page, query.PageSize));
    }
}

/// <summary>RD2 (M2/M3): <c>GET /api/finance/sponsors/facets</c> - the same rows and the same <see cref="SponsorsList.Matches"/>.</summary>
internal sealed class GetSponsorFacetsHandler(
    FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IKitchenSponsorReader kitchen, ICurrentUser user,
    TimeProvider timeProvider) : IQueryHandler<GetSponsorFacetsQuery, SponsorFacets>
{
    public async Task<Result<SponsorFacets>> HandleAsync(GetSponsorFacetsQuery request, CancellationToken ct = default)
    {
        GetSponsorsQuery query = request.Filter;
        if (query.FundId is Guid fundId && SponsorsList.CanSeeMoney(user))
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<SponsorFacets>(scope.Error);
            }
        }

        List<SponsorListItem> all = await SponsorsList.LoadAsync(db, fundContext, suppliers, kitchen, user, timeProvider, query.FundId, ct);
        Dictionary<string, IReadOnlyDictionary<string, int>> facets = new()
        {
            [SponsorsList.SupplierTypeGroup] = all.Where(s => SponsorsList.Matches(s, query, SponsorsList.SupplierTypeGroup))
                .GroupBy(s => s.SupplierType).ToDictionary(g => g.Key, g => g.Count()),
            [SponsorsList.ActiveGroup] = Count(all.Where(s => SponsorsList.Matches(s, query, SponsorsList.ActiveGroup)),
                ("active", s => s.IsActive), ("inactive", s => !s.IsActive)),
        };
        if (SponsorsList.CanSeeMoney(user))
        {
            facets[SponsorsList.MoneyGroup] = Count(all.Where(s => SponsorsList.Matches(s, query, SponsorsList.MoneyGroup)),
                (SponsorsList.Late, s => s.IsLate == true), (SponsorsList.DueThisMonth, s => s.RemainingThisMonth > 0),
                (SponsorsList.AdvanceValue, s => s.Advance > 0));
        }

        if (SponsorsList.CanSeeKitchen(user))
        {
            facets[SponsorsList.KitchenGroup] = Count(all.Where(s => SponsorsList.Matches(s, query, SponsorsList.KitchenGroup)),
                ("yes", s => s.SponsorsKitchen == true));
        }

        return Result.Success(new SponsorFacets(all.Count(s => SponsorsList.Matches(s, query)), facets));
    }

    private static Dictionary<string, int> Count(IEnumerable<SponsorListItem> rows, params (string Key, Func<SponsorListItem, bool> Test)[] values)
    {
        List<SponsorListItem> list = [.. rows];
        return values.ToDictionary(v => v.Key, v => list.Count(v.Test));
    }
}

/// <summary>RD2 (P6): <c>GET /api/finance/sponsors/{id}/dues</c> (Finance.Sponsorships.View) - one sponsor's open
/// installments due up to the end of next month, in scope; four reads (installments with their sponsorship, the grace, the
/// families batch, the members batch).</summary>
internal sealed class GetSponsorDuesHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, IFamilyDirectory families)
    : IQueryHandler<GetSponsorDuesQuery, SponsorDues>
{
    public async Task<Result<SponsorDues>> HandleAsync(GetSponsorDuesQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly until = SponsorshipRanges.MonthEnd(SponsorshipRanges.MonthStart(today).AddMonths(1));
        var rows = await (
                from i in db.SponsorshipInstallments.AsNoTracking()
                join s in SponsorshipOwed.Query(db, fundContext, null) on i.SponsorshipId equals s.Id
                where s.SponsorSupplierId == query.SupplierId && i.State == InstallmentState.Open
                    && i.PaidAmount < i.ExpectedAmount && i.DueDate <= until
                orderby i.DueDate, s.Number, i.SeqNo
                select new { s, i })
            .ToListAsync(ct);
        int grace = await SponsorshipLedger.GraceDaysForAsync(db, query.SupplierId, ct);
        var familyRefs = (await families.GetAsync([.. rows.Select(x => x.s.FamilyId).Distinct()], ct)).ToDictionary(x => x.Id);
        Guid[] memberIds = [.. rows.Select(x => x.s.BeneficiaryId).OfType<Guid>().Distinct()];
        Dictionary<Guid, SponsorshipMemberRef> members = memberIds.Length == 0
            ? []
            : (await families.GetBeneficiariesByIdAsync(memberIds, ct))
                .ToDictionary(m => m.Id, m => new SponsorshipMemberRef(m.Id, m.Number, m.FullNameAr, m.RelationAr, m.IsOrphan));
        return Result.Success(new SponsorDues(grace, until, [.. rows.Select(x => new SponsorDueItem(
            x.s.Id, x.s.Number, x.s.FamilyId, familyRefs.GetValueOrDefault(x.s.FamilyId)?.FullNameAr ?? string.Empty,
            familyRefs.GetValueOrDefault(x.s.FamilyId)?.Number ?? string.Empty, x.s.BeneficiaryId is Guid m ? members.GetValueOrDefault(m) : null,
            x.i.Id, x.i.PeriodStart, x.i.PeriodEnd, x.i.DueDate, x.i.ExpectedAmount, x.i.PaidAmount, x.i.ExpectedAmount - x.i.PaidAmount,
            SponsorshipTotalsCalculator.IsOverdue(x.i, grace, today)))]));
    }
}
