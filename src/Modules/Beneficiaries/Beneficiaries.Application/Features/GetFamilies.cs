using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>BS-A2: the one read shape of a family (list and detail). FAM-A2 (plan §6): the orphan/disability/waiting/identity
/// flags are correlated subqueries IN the page query (on <c>IX_Beneficiaries_FamilyId</c>), never one query per row; the case
/// types and (for a search) the matched members follow in ONE query each - a fixed number of commands whatever the page
/// size. FC-FIX-2 (Part B): the active head is ONE left join (<c>UX_Beneficiaries_OneHead</c> allows at most one), not five
/// subqueries; the members count is the stored <see cref="Family.MembersCount"/> (written by <c>FamilyTotalsService</c> on
/// every membership or status change - the same number); the researcher's opinion is a left join.</summary>
internal static class FamilyReadModel
{
    internal sealed record Row(
        Guid Id, string FamilyNumber, string NameAr, string? Phone, int? DeclaredHouseholdSize,
        string? Address, string? Notes, bool IsActive, FamilyStatus Status, DateOnly? StatusSince, string? StatusReason,
        DateOnly RegisteredOn,
        Guid? PriorityId, string? PriorityNameAr, int? PriorityRank, string? PriorityColorToken,
        Guid? HeadId, string? HeadNumber, string? HeadName, string? HeadNationalId, Guid? HeadSocialStatusId, int MembersCount,
        Guid? IncomeStatusId, string? IncomeStatusNameAr, decimal? MonthlyIncome, string? IncomeSources,
        Guid? MergedIntoId, string? MergedIntoNumber, bool HasOrphans, bool HasDisabledMember, int WaitingCount, int IncompleteIdentityCount,
        Guid? GovernorateId, Guid? CenterId, Guid? VillageId, bool? BenefitsFromFoodBank, bool? HasRationCard,
        int StoredMembers, decimal TotalIncome, decimal TotalExpenses, decimal NetIncome, decimal? IncomePerCapita,
        int TotalNeeds, int OpenNeeds, decimal? OpenFinance, ResearcherOpinion? Opinion);

    /// <summary>FC A1 (rule 3): an ACTIVE person whose stored identity is incomplete - no number, no date of birth, no gender,
    /// or an Egyptian national id that isn't 14 digits (rows from before A1; completed on their next edit). The century and
    /// date checks need the parser, so the list filter is this structural approximation; the person read's
    /// <c>identityComplete</c> is exact.</summary>
    public static System.Linq.Expressions.Expression<Func<Beneficiary, bool>> IdentityIncomplete =>
        m => m.Status == BeneficiaryStatus.Active
            && (m.NationalId == null || m.DateOfBirth == null || m.Gender == null
                || m.IdType == IdType.NationalId && m.NationalId.Length != 14);

    public const string SortByPriorityRank = "priorityRank";
    public const string SortByMembersCount = "membersCount";
    public const string SortByNetIncome = "netIncome";
    public const string SortByOpenNeedsCost = "openNeedsCost";

    /// <summary>The page rows, ordered on the raw join BEFORE the projection - ordering a <see cref="Row"/> record does not
    /// translate (the H17/N9 trap). <c>priorityRank</c>: rank ascending, no priority last; <c>membersCount</c>: most active
    /// members first; then the number either way.</summary>
    // IDE0031 suggests p?.NameAr - not allowed in an expression tree (EF translates this select).
#pragma warning disable IDE0031
    public static IQueryable<Row> Rows(BeneficiariesDbContext db, IQueryable<Family> beneficiaries, bool money, string? sort = null)
    {
        var joined =
            from b in beneficiaries
            join p in db.BeneficiaryPriorities on b.PriorityId equals p.Id into pj
            from p in pj.DefaultIfEmpty()
            join i in db.IncomeStatuses on b.IncomeStatusId equals i.Id into ij
            from i in ij.DefaultIfEmpty()
            join t in db.Families on b.MergedIntoId equals t.Id into tj
            from t in tj.DefaultIfEmpty()
            join h in db.Beneficiaries.Where(m => m.IsHead && m.Status == BeneficiaryStatus.Active) on b.Id equals h.FamilyId into hj
            from h in hj.DefaultIfEmpty()
            join r in db.FamilyResearch on b.Id equals r.Id into rj
            from r in rj.DefaultIfEmpty()
            select new { b, p, i, t, h, r };
        joined = sort switch
        {
            SortByPriorityRank => joined.OrderBy(x => x.p == null).ThenBy(x => x.p.Rank).ThenBy(x => x.b.FamilyNumber),
            SortByMembersCount => joined.OrderByDescending(x => x.b.MembersCount).ThenBy(x => x.b.FamilyNumber),
            SortByNetIncome => joined.OrderBy(x => x.b.NetIncome).ThenBy(x => x.b.FamilyNumber),
            // NWF (Q3): the open finance needs' amount - money, so without Finance.Transactions.View the sort falls back to the number.
            SortByOpenNeedsCost when money => joined.OrderByDescending(x => x.b.OpenFinanceAmount).ThenBy(x => x.b.FamilyNumber),
            _ => joined.OrderBy(x => x.b.FamilyNumber),
        };
        return joined.Select(x => new Row(
            x.b.Id, x.b.FamilyNumber, x.b.NameAr, x.b.Phone, x.b.DeclaredHouseholdSize,
            x.b.Address, x.b.Notes, x.b.IsActive, x.b.Status, x.b.StatusSince, x.b.StatusReason, x.b.RegisteredOn,
            x.b.PriorityId, x.p != null ? x.p.NameAr : null, x.p != null ? (int?)x.p.Rank : null, x.p != null ? x.p.ColorToken : null,
            x.h != null ? (Guid?)x.h.Id : null,
            x.h != null ? x.h.BeneficiaryNumber : null,
            x.h != null ? x.h.FullNameAr : null,
            x.h != null ? x.h.NationalId : null,
            x.h != null ? x.h.SocialStatusId : null,
            x.b.MembersCount,
            x.b.IncomeStatusId, x.i != null ? x.i.NameAr : null, x.b.MonthlyIncome, x.b.IncomeSources,
            x.b.MergedIntoId, x.t != null ? x.t.FamilyNumber : null,
            db.Beneficiaries.Any(m => m.FamilyId == x.b.Id && m.Status == BeneficiaryStatus.Active && m.IsOrphan),
            db.Beneficiaries.Any(m => m.FamilyId == x.b.Id && m.Status == BeneficiaryStatus.Active && m.HasDisability),
            db.Beneficiaries.Count(m => m.FamilyId == x.b.Id && m.IsWaiting),
            db.Beneficiaries.Where(m => m.FamilyId == x.b.Id).Count(IdentityIncomplete),
            x.b.GovernorateId, x.b.CenterId, x.b.VillageId, x.b.BenefitsFromFoodBank, x.b.HasRationCard,
            x.b.MembersCount, x.b.TotalIncome, x.b.TotalExpenses, x.b.NetIncome, x.b.IncomePerCapita,
            x.b.TotalNeedsCount, x.b.OpenNeedsCount, money ? x.b.OpenFinanceAmount : null,
            x.r != null ? x.r.ResearcherOpinion : null));
    }
#pragma warning restore IDE0031

    /// <param name="health">The caller holds <c>Inventory.Families.Members.Health</c>: <c>HasDisabledMember</c> is
    /// health data and is null (absent) otherwise.</param>
    /// <param name="search">The list search, when given: the member each family matched on (if not on its own name or
    /// number).</param>
    public static async Task<IReadOnlyList<FamilySummary>> ToSummariesAsync(
        BeneficiariesDbContext db, IReadOnlyList<Row> rows, bool health, FamilySearch.Pattern? search, CancellationToken ct,
        IReadOnlyDictionary<Guid, int>? activeSponsorships = null,
        IReadOnlyDictionary<Guid, Inventory.Contracts.Lending.FamilyLendingCounts>? lendingCounts = null)
    {
        Guid[] ids = [.. rows.Select(r => r.Id)];
        var links = await db.FamilyCaseTypes
            .Where(l => ids.Contains(l.FamilyId))
            .Join(db.CaseTypes, l => l.CaseTypeId, c => c.Id, (l, c) => new { l.FamilyId, c.Id, c.NameAr })
            .OrderBy(x => x.NameAr).ThenBy(x => x.Id)
            .ToListAsync(ct);
        ILookup<Guid, CaseTypeRef> byFamily = links.ToLookup(x => x.FamilyId, x => new CaseTypeRef(x.Id, x.NameAr));
        Dictionary<Guid, (Guid Id, string Number, string FullNameAr)> matched = search is null || ids.Length == 0
            ? []
            : await FamilySearch.MatchedBeneficiariesAsync(db, ids, search, ct);
        Guid[] socialIds = [.. rows.Select(r => r.HeadSocialStatusId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> socialNames = await db.SocialStatuses.Where(x => socialIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.NameAr, ct);
        Guid[] placeIds = [.. rows.SelectMany(r => new[] { r.GovernorateId, r.CenterId, r.VillageId }).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> places = placeIds.Length == 0 ? [] : (await db.Governorates.Where(x => placeIds.Contains(x.Id)).Select(x => new { x.Id, x.NameAr })
            .Concat(db.Centers.Where(x => placeIds.Contains(x.Id)).Select(x => new { x.Id, x.NameAr }))
            .Concat(db.Villages.Where(x => placeIds.Contains(x.Id)).Select(x => new { x.Id, x.NameAr }))
            .ToListAsync(ct)).ToDictionary(x => x.Id, x => x.NameAr);
        string? Place(Guid? id) => id is Guid g && places.TryGetValue(g, out string? n) ? n : null;
        return [.. rows.Select(r => new FamilySummary(
            r.Id, r.FamilyNumber, r.NameAr, r.Phone, r.DeclaredHouseholdSize, r.Address, r.Notes, r.IsActive,
            r.Status.ToString(), FamilyLabels.FamilyStatusAr(r.Status), r.StatusSince, r.StatusReason,
            r.RegisteredOn, [.. byFamily[r.Id]],
            r.PriorityId is Guid pid ? new PriorityRef(pid, r.PriorityNameAr!, r.PriorityRank!.Value, r.PriorityColorToken!) : null,
            r.HeadId is Guid hid
                ? new FamilyHeadRef(hid, r.HeadNumber!, r.HeadName!, r.HeadNationalId, r.HeadSocialStatusId,
                    r.HeadSocialStatusId is Guid sid && socialNames.TryGetValue(sid, out string? sn) ? sn : null)
                : null,
            r.MembersCount,
            r.IncomeStatusId is Guid iid ? new IncomeStatusRef(iid, r.IncomeStatusNameAr!) : null,
            r.MonthlyIncome, r.IncomeSources,
            r.MergedIntoId is Guid mid ? new MergedIntoRef(mid, r.MergedIntoNumber!) : null,
            r.HasOrphans, r.WaitingCount, r.IncompleteIdentityCount, health ? r.HasDisabledMember : null,
            matched.TryGetValue(r.Id, out (Guid Id, string Number, string FullNameAr) m) ? new MatchedBeneficiaryRef(m.Id, m.Number, m.FullNameAr) : null,
            new FamilyAddressRef(r.GovernorateId, Place(r.GovernorateId), r.CenterId, Place(r.CenterId), r.VillageId, Place(r.VillageId), r.Address),
            r.BenefitsFromFoodBank, r.HasRationCard,
            new FamilyTotals(r.StoredMembers, r.TotalIncome, r.TotalExpenses, r.NetIncome, r.IncomePerCapita, r.TotalNeeds, r.OpenNeeds,
                r.OpenFinance),
            r.Opinion?.ToString(), r.Opinion is ResearcherOpinion op ? CaseDataLabels.Ar(op) : null,
            activeSponsorships?.GetValueOrDefault(r.Id) ?? 0,
            lendingCounts?.GetValueOrDefault(r.Id)?.OpenUnits ?? 0, lendingCounts?.GetValueOrDefault(r.Id)?.OverdueUnits ?? 0))];
    }
}

internal sealed class GetFamiliesHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IFamilySponsorshipReader sponsorships, Inventory.Contracts.Lending.ILendingDirectory lendings,
    FamilyNow now)
    : IQueryHandler<GetFamiliesQuery, IReadOnlyList<FamilySummary>>
{
    public async Task<Result<IReadOnlyList<FamilySummary>>> HandleAsync(GetFamiliesQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasHealth();
        if (query.HasDisabledMember is not null && !health)
        {
            return Result.Failure<IReadOnlyList<FamilySummary>>(FamilyErrors.HealthFilterForbidden);
        }

        if (!health && await NeedFilters.IsSensitiveAsync(db, query, ct))
        {
            // FC-FIX-1: a sensitive need/category filter answers like an unknown id (an empty list), so the answer never
            // says which category is medical.
            return Result.Success<IReadOnlyList<FamilySummary>>(new PagedList<FamilySummary>([], 0));
        }

        // RD2 (M3): the one filter builder, shared with the facet counts.
        IReadOnlyList<Guid>? sponsoredIds = FamilyFilters.UsesSponsored(query) ? await sponsorships.ActiveFamilyIdsAsync(ct) : null;
        FamilyLendingSets? lendingSets = FamilyFilters.UsesLending(query) ? await FamilyLendingSets.ReadAsync(lendings, ct) : null;
        IQueryable<Family> beneficiaries = FamilyFilters.Apply(db, query, health, sponsoredIds, lending: lendingSets,
            waitingOnCaller: query.FollowUp ? await now.WaitingOnCallerAsync(ct) : null);
        FamilySearch.Pattern? search = FamilySearch.For(query.SearchText);

        IQueryable<FamilyReadModel.Row> rows = FamilyReadModel.Rows(db, beneficiaries, Needs.NeedView.CanSeeMoney(currentUser), query.Sort);

        PagedList<FamilyReadModel.Row> page = await rows.ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging
        IReadOnlyDictionary<Guid, int> active = await sponsorships.CountActiveAsync([.. page.Select(r => r.Id)], ct);
        IReadOnlyDictionary<Guid, Inventory.Contracts.Lending.FamilyLendingCounts> lent = await lendings.OpenCountsAsync([.. page.Select(r => r.Id)], ct);
        IReadOnlyList<FamilySummary> summaries = await FamilyReadModel.ToSummariesAsync(db, page, health, search, ct, active, lent);
        if (query.WithNow)
        {
            summaries = await now.FillAsync(summaries, ct);
        }

        return Result.Success<IReadOnlyList<FamilySummary>>(new PagedList<FamilySummary>(summaries, page.TotalCount));
    }
}

internal sealed class GetFamilyHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IFamilySponsorshipReader sponsorships, Inventory.Contracts.Lending.ILendingDirectory lendings,
    FamilyNow now)
    : IQueryHandler<GetFamilyQuery, FamilySummary>
{
    public async Task<Result<FamilySummary>> HandleAsync(GetFamilyQuery query, CancellationToken ct = default)
    {
        List<FamilyReadModel.Row> rows = await FamilyReadModel.Rows(db, db.Families.Where(b => b.Id == query.Id), Needs.NeedView.CanSeeMoney(currentUser)).ToListAsync(ct);
        bool health = currentUser.HasHealth();
        return rows.Count == 0
            ? Result.Failure<FamilySummary>(FamilyErrors.NotFound)
            : Result.Success((await now.FillAsync(await FamilyReadModel.ToSummariesAsync(
                db, rows, health, null, ct, await sponsorships.CountActiveAsync([query.Id], ct), await lendings.OpenCountsAsync([query.Id], ct)), ct))[0]);
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list. BS-A2: the one sort key.</summary>
internal sealed class GetFamiliesPagingValidator : AbstractValidator<GetFamiliesQuery>
{
    public GetFamiliesPagingValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        RuleFor(q => q).Must(q => !FamilyFilters.HasUnknownStatus(q)).OverridePropertyName("Status")
            .WithMessage("الحالة: Active أو Waiting أو Suspended أو Inactive.");
        RuleFor(q => q.Sponsored).Must(v => v is null || v.All(x => x is FamilyFilters.Yes or FamilyFilters.No))
            .WithMessage("الكفالة: yes أو no.");
        RuleFor(q => q.Needs).Must(v => v is null || v.All(x => x is FamilyFilters.Open))
            .WithMessage("قيمة فلتر الاحتياجات: open.");
        RuleFor(q => q.Income).Must(v => v is null || v.All(x => x is FamilyFilters.NegativeNet or FamilyFilters.NoIncome))
            .WithMessage("الدخل: negativeNet أو noIncome.");
        RuleFor(q => q.Lending).Must(v => v is null || v.All(x => x is FamilyFilters.Has or FamilyFilters.Overdue or FamilyFilters.OpenEnded or FamilyFilters.None))
            .WithMessage("العهد المعارة: has أو overdue أو open-ended أو none.");
        RuleFor(q => q.Sort).Must(s => s is null or FamilyReadModel.SortByPriorityRank or FamilyReadModel.SortByMembersCount
                or FamilyReadModel.SortByNetIncome or FamilyReadModel.SortByOpenNeedsCost)
            .WithMessage("الترتيب المتاح: priorityRank أو membersCount أو netIncome أو openNeedsCost.");
        RuleFor(q => q.ResearcherOpinion).Must(s => s is null || EnumInput.TryParseDefined(s, out ResearcherOpinion _))
            .WithMessage("رأي الباحث: Deserving أو NotDeserving أو NeedsCompletion.");
    }
}

/// <summary>
/// RD2 (redesign v2, A2, P2/M3): the facet counts beside the families list. The same <see cref="FamilyFilters.Apply"/> as
/// the list, once per group with that group's own filter left out, then ONE grouped query per group - a fixed number of
/// commands whatever the data size. Same gate and same health rules as the list (a sensitive need/category filter without
/// Health answers zero everywhere, like the list's empty page). <c>center</c> appears only when exactly one governorate is
/// chosen and <c>village</c> only when exactly one centre is (dependent groups, v2 §4.2).
/// </summary>
internal sealed class GetFamilyFacetsHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IFamilySponsorshipReader sponsorships, Inventory.Contracts.Lending.ILendingDirectory lendings,
    FamilyNow now)
    : IQueryHandler<GetFamilyFacetsQuery, FamilyFacets>
{
    public async Task<Result<FamilyFacets>> HandleAsync(GetFamilyFacetsQuery request, CancellationToken ct = default)
    {
        GetFamiliesQuery query = request.Filter;
        bool health = currentUser.HasHealth();
        if (query.HasDisabledMember is not null && !health)
        {
            return Result.Failure<FamilyFacets>(FamilyErrors.HealthFilterForbidden);
        }

        List<string> groups = [FamilyFilters.Status, FamilyFilters.Priority, FamilyFilters.Governorate, FamilyFilters.CaseType,
            FamilyFilters.Sponsored, FamilyFilters.Needs, FamilyFilters.Income, FamilyFilters.Lending, FamilyFilters.FollowUp, FamilyFilters.OnWaitingList];
        if (FamilyFilters.Values(query.GovernorateIds, query.GovernorateId).Count == 1)
        {
            groups.Insert(3, FamilyFilters.Center);
            if (FamilyFilters.Values(query.CenterIds, query.CenterId).Count == 1)
            {
                groups.Insert(4, FamilyFilters.Village);
            }
        }

        if (!health && await NeedFilters.IsSensitiveAsync(db, query, ct))
        {
            return Result.Success(new FamilyFacets(0, groups.ToDictionary(g => g, _ => (IReadOnlyDictionary<string, int>)new Dictionary<string, int>())));
        }

        IReadOnlyList<Guid> sponsoredIds = await sponsorships.ActiveFamilyIdsAsync(ct);
        FamilyLendingSets lendingSets = await FamilyLendingSets.ReadAsync(lendings, ct);
        Guid[] waitingOnCaller = await now.WaitingOnCallerAsync(ct);
        int total = await FamilyFilters.Apply(db, query, health, sponsoredIds, lending: lendingSets, waitingOnCaller: waitingOnCaller).CountAsync(ct);
        Dictionary<string, IReadOnlyDictionary<string, int>> facets = [];
        foreach (string group in groups)
        {
            IQueryable<Family> filtered = FamilyFilters.Apply(db, query, health, sponsoredIds, except: group, lending: lendingSets, waitingOnCaller: waitingOnCaller);
            facets[group] = await FamilyFilters.CountAsync(db, group, filtered, health, sponsoredIds, ct, lendingSets, waitingOnCaller);
        }

        return Result.Success(new FamilyFacets(total, facets));
    }
}

/// <summary>RD2: the facets take the list's filters - the same rules (status, sponsored, needs, income values).</summary>
internal sealed class GetFamilyFacetsValidator : AbstractValidator<GetFamilyFacetsQuery>
{
    public GetFamilyFacetsValidator() => RuleFor(q => q.Filter).SetValidator(new GetFamiliesPagingValidator());
}
