using Beneficiaries.Contracts;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using Finance.Contracts.Parties;
using FluentValidation;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Beneficiaries.Application.Features.Spn;

/// <summary>
/// SPN: «الكفلاء والمتبرعون» on the new engine. ONE builder (<see cref="LoadAsync"/>) and ONE filter (<see cref="Matches"/>)
/// serve the list, its facets and one sponsor, so a query string can never filter two ways. The donors come from
/// <see cref="ISupplierDirectory.ListDonorsAsync"/> (filtered and paged in memory); the money from the engine's own rules -
/// <see cref="SpnDues"/> per member and <see cref="SpnCover"/> over his approved payments, the sponsor report's computation - in
/// a fixed number of queries. Without Sponsorships.View no money query runs and every money field is null.
/// </summary>
internal static class SpnSponsorsList
{
    public const string SupplierTypeGroup = "supplierType";
    public const string ActiveGroup = "active";
    public const string MoneyGroup = "money";
    public const string KitchenGroup = "kitchen";
    public const string Late = "late";
    public const string DueThisMonth = "dueThisMonth";
    public const string AdvanceValue = "advance";

    public static readonly string[] DonorTypes = ["DonorIndividual", "DonorOrganisation", "Government", "Other"];

    public static bool CanSeeMoney(ICurrentUser user) => user.HasPermission(BeneficiariesPermissions.Sponsorships.View);

    public static bool CanSeeKitchen(ICurrentUser user) =>
        user.HasPermission(KitchenPermissions.Meals.View) || user.HasPermission(KitchenPermissions.Production.View);

    public static async Task<List<SpnSponsorListItem>> LoadAsync(
        BeneficiariesDbContext db, ISponsorshipMoneyReader sponsorshipMoney, ISupplierDirectory suppliers, IKitchenSponsorReader kitchen,
        ICurrentUser user, TimeProvider timeProvider, Guid? fundId, CancellationToken ct, Guid? onlyId = null)
    {
        IReadOnlyList<SupplierDonorRef> donors = await suppliers.ListDonorsAsync(ct);
        if (onlyId is Guid only)
        {
            donors = [.. donors.Where(d => d.Id == only)];
        }

        HashSet<Guid>? kitchenIds = CanSeeKitchen(user) ? [.. await kitchen.SponsoredSupplierIdsAsync(ct)] : null;

        // SPN-R: the live needs each sponsor receives himself («احتياجات له») - one grouped query.
        Dictionary<Guid, int> forHim = await db.SponsorNeeds.AsNoTracking()
            .Where(n => n.RecipientSupplierId != null && (onlyId == null || n.RecipientSupplierId == onlyId)
                && n.Status != SponsorNeedStatus.Cancelled && n.Status != SponsorNeedStatus.Ended)
            .GroupBy(n => n.RecipientSupplierId!.Value).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.N, ct);
        if (!CanSeeMoney(user))
        {
            return [.. donors.Select(d => Row(d, null, kitchenIds) with { LiveNeedsForSponsor = forHim.GetValueOrDefault(d.Id) })];
        }

        Dictionary<Guid, Money> money = await MoneyAsync(db, sponsorshipMoney, timeProvider, fundId, onlyId, ct);
        return [.. donors.Select(d => Row(d, money.GetValueOrDefault(d.Id) ?? Money.Zero, kitchenIds) with { LiveNeedsForSponsor = forHim.GetValueOrDefault(d.Id) })];
    }

    private sealed record Money(
        int Active, decimal Required, decimal Paid, decimal Remaining, decimal LateEarlier, decimal Advance, DateOnly? LastPayment, bool IsLate)
    {
        public static readonly Money Zero = new(0, 0, 0, 0, 0, 0, null, false);
    }

    /// <summary>Per sponsor, for the current month: required = his dues inside the month; paid = the part of them his approved
    /// payments cover (oldest first); late earlier = uncovered dues before the month past their grace; advance = paid beyond
    /// what is due by today. A payment undone in Finance is not counted, as on the dashboard. Draft sponsorships are left out.</summary>
    private static async Task<Dictionary<Guid, Money>> MoneyAsync(
        BeneficiariesDbContext db, ISponsorshipMoneyReader sponsorshipMoney, TimeProvider timeProvider, Guid? fundId, Guid? onlyId,
        CancellationToken ct)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly monthStart = new(today.Year, today.Month, 1);
        DateOnly monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var sponsorships = await db.Sponsorships.AsNoTracking()
            .Where(s => s.Status != SponsorshipStatus.Draft && (fundId == null || s.FundId == fundId))
            .Select(s => new { s.Id, s.Status }).ToListAsync(ct);
        var status = sponsorships.ToDictionary(s => s.Id, s => s.Status);
        Guid[] spsIds = [.. status.Keys];
        List<SponsorshipMember> members = await db.SponsorshipMembers.AsNoTracking()
            .Where(m => spsIds.Contains(m.SponsorshipId) && (onlyId == null || m.SupplierId == onlyId)).ToListAsync(ct);
        if (members.Count == 0)
        {
            return [];
        }

        int grace = (await SpnRules.SettingsAsync(db, ct)).GraceDays;
        Guid[] memberSps = [.. members.Select(m => m.SponsorshipId).Distinct()];
        List<SpnDue> dues = await SpnDues.LoadAsync(db, memberSps, monthEnd, ct);
        ILookup<Guid?, SpnDue> byMember = dues.ToLookup(d => d.MemberId);
        Guid[] memberIds = [.. members.Select(m => m.Id)];
        IQueryable<SponsorPayment> ofMembers = db.SponsorPayments.AsNoTracking().Where(p => memberIds.Contains(p.MemberId));
        Guid[] undone = await SpnFinanceStates.UndonePaymentsAsync(sponsorshipMoney, ofMembers, ct);
        var payments = await ofMembers
            .Where(p => !undone.Contains(p.Id) && p.Status == SponsorPaymentStatus.Approved)
            .Select(p => new { p.MemberId, p.Amount, p.PaidOn }).ToListAsync(ct);
        ILookup<Guid, (decimal Amount, DateOnly PaidOn)> paid = payments.ToLookup(p => p.MemberId, p => (p.Amount, p.PaidOn));

        Dictionary<Guid, Money> result = [];
        foreach (IGrouping<Guid, SponsorshipMember> sponsor in members.GroupBy(m => m.SupplierId))
        {
            int active = sponsor.Where(m => m.Status == MemberStatus.Active && status[m.SponsorshipId] == SponsorshipStatus.Active)
                .Select(m => m.SponsorshipId).Distinct().Count();
            decimal required = 0, covered = 0, lateEarlier = 0, advance = 0;
            bool late = false;
            DateOnly? last = null;
            foreach (SponsorshipMember member in sponsor)
            {
                List<SpnDue> own = [.. byMember[member.Id]];
                decimal approved = paid[member.Id].Sum(p => p.Amount);
                SpnCoverage cover = SpnCover.Apply(own, approved, today, grace);
                for (int i = 0; i < own.Count; i++)
                {
                    if (own[i].Day >= monthStart)
                    {
                        required += own[i].Amount;
                        covered += cover.Covered[i];
                    }
                    else if (cover.Covered[i] < own[i].Amount && own[i].Day.AddDays(grace) < today)
                    {
                        lateEarlier += own[i].Amount - cover.Covered[i];
                    }
                }

                advance += cover.Advance;
                late |= cover.Late > 0;
                DateOnly? mine = paid[member.Id].Select(p => (DateOnly?)p.PaidOn).Max();
                if (mine is not null && (last is null || mine > last))
                {
                    last = mine;
                }
            }

            result[sponsor.Key] = new Money(active, required, covered, required - covered, lateEarlier, advance, last, late);
        }

        return result;
    }

    private static SpnSponsorListItem Row(SupplierDonorRef d, Money? m, HashSet<Guid>? kitchenIds) =>
        new(d.Id, d.NameAr, d.SupplierType, d.Phone, d.Email, d.ContactPerson, d.IsActive, d.CreatedAtUtc,
            m?.Active, m?.Required, m?.Required, m?.Paid, m?.Remaining, m?.LateEarlier,
            m is null ? null : m.Remaining + m.LateEarlier, m?.Advance, m?.LastPayment, m?.IsLate,
            kitchenIds?.Contains(d.Id), d.Address, d.TaxNumber, d.Notes);

    /// <summary>THE filter of the list and its facets; <paramref name="except"/> leaves out one group's own filter.</summary>
    public static bool Matches(SpnSponsorListItem s, GetSpnSponsorListQuery q, string? except = null)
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

    public static IEnumerable<SpnSponsorListItem> Sorted(IEnumerable<SpnSponsorListItem> rows) =>
        rows.OrderByDescending(s => s.TotalDue ?? 0m).ThenBy(s => s.NameAr).ThenBy(s => s.Id);
}

internal sealed class GetSpnSponsorListValidator : AbstractValidator<GetSpnSponsorListQuery>
{
    public GetSpnSponsorListValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        RuleFor(q => q.Types).Must(v => v is null || v.All(t => SpnSponsorsList.DonorTypes.Contains(t))).WithMessage("نوع الكافل غير معروف.");
        RuleFor(q => q.Active).Must(v => v is null || v.All(t => t is "active" or "inactive")).WithMessage("الحالة: active أو inactive.");
        RuleFor(q => q.Money).Must(v => v is null || v.All(t => t is SpnSponsorsList.Late or SpnSponsorsList.DueThisMonth or SpnSponsorsList.AdvanceValue))
            .WithMessage("المستحقات: late أو dueThisMonth أو advance.");
        RuleFor(q => q.Kitchen).Must(v => v is null || v.All(t => t == "yes")).WithMessage("رعاية المطبخ: yes.");
    }
}

internal sealed class GetSpnSponsorFacetsValidator : AbstractValidator<GetSpnSponsorFacetsQuery>
{
    public GetSpnSponsorFacetsValidator() => RuleFor(q => q.Filter).SetValidator(new GetSpnSponsorListValidator());
}

/// <summary><c>GET /api/spn/sponsors</c> - gated Suppliers.View OR Sponsorships.View.</summary>
internal sealed class GetSpnSponsorListHandler(
    BeneficiariesDbContext db, ISponsorshipMoneyReader sponsorshipMoney, ISupplierDirectory suppliers, IKitchenSponsorReader kitchen,
    ICurrentUser user, TimeProvider timeProvider)
    : IQueryHandler<GetSpnSponsorListQuery, IReadOnlyList<SpnSponsorListItem>>
{
    public async Task<Result<IReadOnlyList<SpnSponsorListItem>>> HandleAsync(GetSpnSponsorListQuery query, CancellationToken ct = default)
    {
        List<SpnSponsorListItem> all = await SpnSponsorsList.LoadAsync(db, sponsorshipMoney, suppliers, kitchen, user, timeProvider, query.FundId, ct);
        List<SpnSponsorListItem> rows = [.. SpnSponsorsList.Sorted(all.Where(s => SpnSponsorsList.Matches(s, query)))];
        return Result.Success<IReadOnlyList<SpnSponsorListItem>>(rows.ToPagedList(query.Page, query.PageSize));
    }
}

/// <summary><c>GET /api/spn/sponsors/facets</c> - the same rows and the same <see cref="SpnSponsorsList.Matches"/>.</summary>
internal sealed class GetSpnSponsorFacetsHandler(
    BeneficiariesDbContext db, ISponsorshipMoneyReader sponsorshipMoney, ISupplierDirectory suppliers, IKitchenSponsorReader kitchen,
    ICurrentUser user, TimeProvider timeProvider)
    : IQueryHandler<GetSpnSponsorFacetsQuery, SpnSponsorFacets>
{
    public async Task<Result<SpnSponsorFacets>> HandleAsync(GetSpnSponsorFacetsQuery request, CancellationToken ct = default)
    {
        GetSpnSponsorListQuery query = request.Filter;
        List<SpnSponsorListItem> all = await SpnSponsorsList.LoadAsync(db, sponsorshipMoney, suppliers, kitchen, user, timeProvider, query.FundId, ct);
        Dictionary<string, IReadOnlyDictionary<string, int>> facets = new()
        {
            [SpnSponsorsList.SupplierTypeGroup] = all.Where(s => SpnSponsorsList.Matches(s, query, SpnSponsorsList.SupplierTypeGroup))
                .GroupBy(s => s.SupplierType).ToDictionary(g => g.Key, g => g.Count()),
            [SpnSponsorsList.ActiveGroup] = Count(all.Where(s => SpnSponsorsList.Matches(s, query, SpnSponsorsList.ActiveGroup)),
                ("active", s => s.IsActive), ("inactive", s => !s.IsActive)),
        };
        if (SpnSponsorsList.CanSeeMoney(user))
        {
            facets[SpnSponsorsList.MoneyGroup] = Count(all.Where(s => SpnSponsorsList.Matches(s, query, SpnSponsorsList.MoneyGroup)),
                (SpnSponsorsList.Late, s => s.IsLate == true), (SpnSponsorsList.DueThisMonth, s => s.RemainingThisMonth > 0),
                (SpnSponsorsList.AdvanceValue, s => s.Advance > 0));
        }

        if (SpnSponsorsList.CanSeeKitchen(user))
        {
            facets[SpnSponsorsList.KitchenGroup] = Count(all.Where(s => SpnSponsorsList.Matches(s, query, SpnSponsorsList.KitchenGroup)),
                ("yes", s => s.SponsorsKitchen == true));
        }

        return Result.Success(new SpnSponsorFacets(all.Count(s => SpnSponsorsList.Matches(s, query)), facets));
    }

    private static Dictionary<string, int> Count(IEnumerable<SpnSponsorListItem> rows, params (string Key, Func<SpnSponsorListItem, bool> Test)[] values)
    {
        List<SpnSponsorListItem> list = [.. rows];
        return values.ToDictionary(v => v.Key, v => list.Count(v.Test));
    }
}

/// <summary><c>GET /api/spn/sponsors/{id}</c> - one sponsor, the list's row shape and redaction; 404 for a vendor or an unknown id.</summary>
internal sealed class GetSpnSponsorHandler(
    BeneficiariesDbContext db, ISponsorshipMoneyReader sponsorshipMoney, ISupplierDirectory suppliers, IKitchenSponsorReader kitchen,
    ICurrentUser user, TimeProvider timeProvider)
    : IQueryHandler<GetSpnSponsorQuery, SpnSponsorListItem>
{
    public async Task<Result<SpnSponsorListItem>> HandleAsync(GetSpnSponsorQuery query, CancellationToken ct = default)
    {
        List<SpnSponsorListItem> rows = await SpnSponsorsList.LoadAsync(db, sponsorshipMoney, suppliers, kitchen, user, timeProvider, null, ct, query.SupplierId);
        return rows.Count == 0 ? SponsorErrors.SponsorNotFound : rows[0];
    }
}
