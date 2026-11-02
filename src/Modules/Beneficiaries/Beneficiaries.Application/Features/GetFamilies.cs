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

/// <summary>BS-A2: the one read shape of a family (list and detail). FAM-A2 (plan §6): the head, the active members' count
/// and the orphan/disability flags are correlated subqueries IN the page query (on <c>IX_Beneficiaries_FamilyId</c>), never
/// one query per row; the case types and (for a search) the matched members follow in ONE query each - a fixed number of
/// commands whatever the page size.</summary>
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
        int TotalNeeds, int OpenNeeds, int WaitingLines, decimal OneTimeCost, decimal MonthlyCost, ResearcherOpinion? Opinion);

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
    public static IQueryable<Row> Rows(BeneficiariesDbContext db, IQueryable<Family> beneficiaries, string? sort = null)
    {
        var joined =
            from b in beneficiaries
            join p in db.BeneficiaryPriorities on b.PriorityId equals p.Id into pj
            from p in pj.DefaultIfEmpty()
            join i in db.IncomeStatuses on b.IncomeStatusId equals i.Id into ij
            from i in ij.DefaultIfEmpty()
            join t in db.Families on b.MergedIntoId equals t.Id into tj
            from t in tj.DefaultIfEmpty()
            select new { b, p, i, t };
        joined = sort switch
        {
            SortByPriorityRank => joined.OrderBy(x => x.p == null).ThenBy(x => x.p.Rank).ThenBy(x => x.b.FamilyNumber),
            SortByMembersCount => joined
                .OrderByDescending(x => db.Beneficiaries.Count(m => m.FamilyId == x.b.Id && m.Status == BeneficiaryStatus.Active))
                .ThenBy(x => x.b.FamilyNumber),
            SortByNetIncome => joined.OrderBy(x => x.b.NetIncome).ThenBy(x => x.b.FamilyNumber),
            SortByOpenNeedsCost => joined.OrderByDescending(x => x.b.OpenNeedsOneTimeCost + x.b.OpenNeedsMonthlyCost * 12).ThenBy(x => x.b.FamilyNumber),
            _ => joined.OrderBy(x => x.b.FamilyNumber),
        };
        return joined.Select(x => new Row(
            x.b.Id, x.b.FamilyNumber, x.b.NameAr, x.b.Phone, x.b.DeclaredHouseholdSize,
            x.b.Address, x.b.Notes, x.b.IsActive, x.b.Status, x.b.StatusSince, x.b.StatusReason, x.b.RegisteredOn,
            x.b.PriorityId, x.p != null ? x.p.NameAr : null, x.p != null ? (int?)x.p.Rank : null, x.p != null ? x.p.ColorToken : null,
            db.Beneficiaries.Where(m => m.FamilyId == x.b.Id && m.IsHead && m.Status == BeneficiaryStatus.Active).Select(m => (Guid?)m.Id).FirstOrDefault(),
            db.Beneficiaries.Where(m => m.FamilyId == x.b.Id && m.IsHead && m.Status == BeneficiaryStatus.Active).Select(m => m.BeneficiaryNumber).FirstOrDefault(),
            db.Beneficiaries.Where(m => m.FamilyId == x.b.Id && m.IsHead && m.Status == BeneficiaryStatus.Active).Select(m => m.FullNameAr).FirstOrDefault(),
            db.Beneficiaries.Where(m => m.FamilyId == x.b.Id && m.IsHead && m.Status == BeneficiaryStatus.Active).Select(m => m.NationalId).FirstOrDefault(),
            db.Beneficiaries.Where(m => m.FamilyId == x.b.Id && m.IsHead && m.Status == BeneficiaryStatus.Active).Select(m => m.SocialStatusId).FirstOrDefault(),
            db.Beneficiaries.Count(m => m.FamilyId == x.b.Id && m.Status == BeneficiaryStatus.Active),
            x.b.IncomeStatusId, x.i != null ? x.i.NameAr : null, x.b.MonthlyIncome, x.b.IncomeSources,
            x.b.MergedIntoId, x.t != null ? x.t.FamilyNumber : null,
            db.Beneficiaries.Any(m => m.FamilyId == x.b.Id && m.Status == BeneficiaryStatus.Active && m.IsOrphan),
            db.Beneficiaries.Any(m => m.FamilyId == x.b.Id && m.Status == BeneficiaryStatus.Active && m.HasDisability),
            db.Beneficiaries.Count(m => m.FamilyId == x.b.Id && m.IsWaiting),
            db.Beneficiaries.Where(m => m.FamilyId == x.b.Id).Count(IdentityIncomplete),
            x.b.GovernorateId, x.b.CenterId, x.b.VillageId, x.b.BenefitsFromFoodBank, x.b.HasRationCard,
            x.b.MembersCount, x.b.TotalIncome, x.b.TotalExpenses, x.b.NetIncome, x.b.IncomePerCapita,
            x.b.TotalNeedsCount, x.b.OpenNeedsCount, x.b.WaitingLinesCount, x.b.OpenNeedsOneTimeCost, x.b.OpenNeedsMonthlyCost,
            db.FamilyResearch.Where(r => r.Id == x.b.Id).Select(r => r.ResearcherOpinion).FirstOrDefault()));
    }
#pragma warning restore IDE0031

    /// <param name="health">The caller holds <c>Inventory.Families.Members.Health</c>: <c>HasDisabledMember</c> is
    /// health data and is null (absent) otherwise.</param>
    /// <param name="search">The list search, when given: the member each family matched on (if not on its own name or
    /// number).</param>
    public static async Task<IReadOnlyList<FamilySummary>> ToSummariesAsync(
        BeneficiariesDbContext db, IReadOnlyList<Row> rows, bool health, FamilySearch.Pattern? search, CancellationToken ct)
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
                r.WaitingLines, r.OneTimeCost, r.MonthlyCost),
            r.Opinion?.ToString(), r.Opinion is ResearcherOpinion op ? CaseDataLabels.Ar(op) : null))];
    }
}

internal sealed class GetFamiliesHandler(BeneficiariesDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetFamiliesQuery, IReadOnlyList<FamilySummary>>
{
    public async Task<Result<IReadOnlyList<FamilySummary>>> HandleAsync(GetFamiliesQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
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

        IQueryable<Family> beneficiaries = db.Families;
        if (!query.IncludeInactive)
        {
            beneficiaries = beneficiaries.Where(b => b.IsActive);
        }

        // RV3 (INV-F14): escaped like every other search. FAM-A2: the family search (FamilySearch).
        FamilySearch.Pattern? search = FamilySearch.For(query.SearchText);
        if (search is not null)
        {
            beneficiaries = FamilySearch.Apply(db, beneficiaries, search);
        }

        // BS-A2: any match among the family's case types; the priority filter.
        if (query.CaseTypeId is Guid caseTypeId)
        {
            beneficiaries = beneficiaries.Where(b => db.FamilyCaseTypes.Any(l => l.FamilyId == b.Id && l.CaseTypeId == caseTypeId));
        }

        if (query.PriorityId is Guid priorityId)
        {
            beneficiaries = beneficiaries.Where(b => b.PriorityId == priorityId);
        }

        // FAM-A2 (plan §6): the family's income; any ACTIVE member an orphan, disabled, or with the education status.
        if (query.IncomeStatusId is Guid incomeStatusId)
        {
            beneficiaries = beneficiaries.Where(b => b.IncomeStatusId == incomeStatusId);
        }

        if (query.HasOrphans is bool orphans)
        {
            beneficiaries = beneficiaries.Where(b => db.Beneficiaries.Any(m => m.FamilyId == b.Id && m.Status == BeneficiaryStatus.Active && m.IsOrphan) == orphans);
        }

        if (query.HasDisabledMember is bool disabled)
        {
            beneficiaries = beneficiaries.Where(b => db.Beneficiaries.Any(m => m.FamilyId == b.Id && m.Status == BeneficiaryStatus.Active && m.HasDisability) == disabled);
        }

        if (query.EducationStatusId is Guid educationStatusId)
        {
            beneficiaries = beneficiaries.Where(b => db.Beneficiaries.Any(m => m.FamilyId == b.Id && m.Status == BeneficiaryStatus.Active && m.EducationStatusId == educationStatusId));
        }

        if (query.MergedIntoId is Guid mergedIntoId)
        {
            beneficiaries = beneficiaries.Where(b => b.MergedIntoId == mergedIntoId);
        }

        // FC A1: the family status filter (an explicit Inactive also needs includeInactive) and «بيانات هوية ناقصة».
        if (EnumInput.TryParseDefined(query.Status, out FamilyStatus status))
        {
            beneficiaries = beneficiaries.Where(b => b.Status == status);
        }

        if (query.MissingIdentity is bool missing)
        {
            beneficiaries = beneficiaries.Where(b => db.Beneficiaries.Where(m => m.FamilyId == b.Id).Any(FamilyReadModel.IdentityIncomplete) == missing);
        }

        // FC A2 (plan §4): the address, money and research filters.
        if (query.GovernorateId is Guid governorateId)
        {
            beneficiaries = beneficiaries.Where(b => b.GovernorateId == governorateId);
        }

        if (query.CenterId is Guid centerId)
        {
            beneficiaries = beneficiaries.Where(b => b.CenterId == centerId);
        }

        if (query.VillageId is Guid villageId)
        {
            beneficiaries = beneficiaries.Where(b => b.VillageId == villageId);
        }

        if (query.NoStandardAddress is bool noAddress)
        {
            beneficiaries = beneficiaries.Where(b => b.GovernorateId == null == noAddress);
        }

        if (query.NetIncomeMin is decimal netMin)
        {
            beneficiaries = beneficiaries.Where(b => b.NetIncome >= netMin);
        }

        if (query.NetIncomeMax is decimal netMax)
        {
            beneficiaries = beneficiaries.Where(b => b.NetIncome <= netMax);
        }

        if (query.IncomePerCapitaMin is decimal pcMin)
        {
            beneficiaries = beneficiaries.Where(b => b.IncomePerCapita >= pcMin);
        }

        if (query.IncomePerCapitaMax is decimal pcMax)
        {
            beneficiaries = beneficiaries.Where(b => b.IncomePerCapita <= pcMax);
        }

        if (EnumInput.TryParseDefined(query.ResearcherOpinion, out ResearcherOpinion opinion))
        {
            beneficiaries = beneficiaries.Where(b => db.FamilyResearch.Any(r => r.Id == b.Id && r.ResearcherOpinion == opinion));
        }

        // FC A3 (plan §4): the needs filters. A sensitive root/category is a health filter (an empty list without the permission, FC-FIX-1).
        beneficiaries = NeedFilters.Apply(db, beneficiaries, query, health);

        IQueryable<FamilyReadModel.Row> rows = FamilyReadModel.Rows(db, beneficiaries, query.Sort);

        PagedList<FamilyReadModel.Row> page = await rows.ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging
        IReadOnlyList<FamilySummary> summaries = await FamilyReadModel.ToSummariesAsync(db, page, health, search, ct);
        return Result.Success<IReadOnlyList<FamilySummary>>(new PagedList<FamilySummary>(summaries, page.TotalCount));
    }
}

internal sealed class GetFamilyHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : IQueryHandler<GetFamilyQuery, FamilySummary>
{
    public async Task<Result<FamilySummary>> HandleAsync(GetFamilyQuery query, CancellationToken ct = default)
    {
        List<FamilyReadModel.Row> rows = await FamilyReadModel.Rows(db, db.Families.Where(b => b.Id == query.Id)).ToListAsync(ct);
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        return rows.Count == 0
            ? Result.Failure<FamilySummary>(FamilyErrors.NotFound)
            : Result.Success((await FamilyReadModel.ToSummariesAsync(db, rows, health, null, ct))[0]);
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list. BS-A2: the one sort key.</summary>
internal sealed class GetFamiliesPagingValidator : AbstractValidator<GetFamiliesQuery>
{
    public GetFamiliesPagingValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out FamilyStatus _))
            .WithMessage("الحالة: Active أو Waiting أو Suspended أو Inactive.");
        RuleFor(q => q.Sort).Must(s => s is null or FamilyReadModel.SortByPriorityRank or FamilyReadModel.SortByMembersCount
                or FamilyReadModel.SortByNetIncome or FamilyReadModel.SortByOpenNeedsCost)
            .WithMessage("الترتيب المتاح: priorityRank أو membersCount أو netIncome أو openNeedsCost.");
        RuleFor(q => q.ResearcherOpinion).Must(s => s is null || EnumInput.TryParseDefined(s, out ResearcherOpinion _))
            .WithMessage("رأي الباحث: Deserving أو NotDeserving أو NeedsCompletion.");
    }
}
