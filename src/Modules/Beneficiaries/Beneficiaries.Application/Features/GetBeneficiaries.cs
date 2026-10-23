using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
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
/// and the orphan/disability flags are correlated subqueries IN the page query (on <c>IX_FamilyMembers_FamilyId</c>), never
/// one query per row; the case types and (for a search) the matched members follow in ONE query each - a fixed number of
/// commands whatever the page size.</summary>
internal static class BeneficiaryReadModel
{
    internal sealed record Row(
        Guid Id, string BeneficiaryNumber, string FullNameAr, string? Phone, Guid SocialStatusId, int? HouseholdSize,
        string? Address, string? Notes, bool IsActive, DateOnly RegisteredOn,
        Guid? PriorityId, string? PriorityNameAr, int? PriorityRank, string? PriorityColorToken,
        Guid? HeadId, string? HeadNumber, string? HeadName, string? HeadNationalId, int MembersCount,
        Guid? IncomeStatusId, string? IncomeStatusNameAr, decimal? MonthlyIncome, string? IncomeSources,
        Guid? MergedIntoId, string? MergedIntoNumber, bool HasOrphans, bool HasDisabledMember);

    public const string SortByPriorityRank = "priorityRank";
    public const string SortByMembersCount = "membersCount";

    /// <summary>The page rows, ordered on the raw join BEFORE the projection - ordering a <see cref="Row"/> record does not
    /// translate (the H17/N9 trap). <c>priorityRank</c>: rank ascending, no priority last; <c>membersCount</c>: most active
    /// members first; then the number either way.</summary>
    // IDE0031 suggests p?.NameAr - not allowed in an expression tree (EF translates this select).
#pragma warning disable IDE0031
    public static IQueryable<Row> Rows(BeneficiariesDbContext db, IQueryable<Beneficiary> beneficiaries, string? sort = null)
    {
        var joined =
            from b in beneficiaries
            join p in db.BeneficiaryPriorities on b.PriorityId equals p.Id into pj
            from p in pj.DefaultIfEmpty()
            join i in db.IncomeStatuses on b.IncomeStatusId equals i.Id into ij
            from i in ij.DefaultIfEmpty()
            join t in db.Beneficiaries on b.MergedIntoId equals t.Id into tj
            from t in tj.DefaultIfEmpty()
            select new { b, p, i, t };
        joined = sort switch
        {
            SortByPriorityRank => joined.OrderBy(x => x.p == null).ThenBy(x => x.p.Rank).ThenBy(x => x.b.BeneficiaryNumber),
            SortByMembersCount => joined
                .OrderByDescending(x => db.FamilyMembers.Count(m => m.FamilyId == x.b.Id && m.Status == MemberStatus.Active))
                .ThenBy(x => x.b.BeneficiaryNumber),
            _ => joined.OrderBy(x => x.b.BeneficiaryNumber),
        };
        return joined.Select(x => new Row(
            x.b.Id, x.b.BeneficiaryNumber, x.b.FullNameAr, x.b.Phone, x.b.SocialStatusId, x.b.HouseholdSize,
            x.b.Address, x.b.Notes, x.b.IsActive, x.b.RegisteredOn,
            x.b.PriorityId, x.p != null ? x.p.NameAr : null, x.p != null ? (int?)x.p.Rank : null, x.p != null ? x.p.ColorToken : null,
            db.FamilyMembers.Where(m => m.FamilyId == x.b.Id && m.IsHead && m.Status == MemberStatus.Active).Select(m => (Guid?)m.Id).FirstOrDefault(),
            db.FamilyMembers.Where(m => m.FamilyId == x.b.Id && m.IsHead && m.Status == MemberStatus.Active).Select(m => m.MemberNumber).FirstOrDefault(),
            db.FamilyMembers.Where(m => m.FamilyId == x.b.Id && m.IsHead && m.Status == MemberStatus.Active).Select(m => m.FullNameAr).FirstOrDefault(),
            db.FamilyMembers.Where(m => m.FamilyId == x.b.Id && m.IsHead && m.Status == MemberStatus.Active).Select(m => m.NationalId).FirstOrDefault(),
            db.FamilyMembers.Count(m => m.FamilyId == x.b.Id && m.Status == MemberStatus.Active),
            x.b.IncomeStatusId, x.i != null ? x.i.NameAr : null, x.b.MonthlyIncome, x.b.IncomeSources,
            x.b.MergedIntoId, x.t != null ? x.t.BeneficiaryNumber : null,
            db.FamilyMembers.Any(m => m.FamilyId == x.b.Id && m.Status == MemberStatus.Active && m.IsOrphan),
            db.FamilyMembers.Any(m => m.FamilyId == x.b.Id && m.Status == MemberStatus.Active && m.HasDisability)));
    }
#pragma warning restore IDE0031

    /// <param name="health">The caller holds <c>Inventory.Beneficiaries.Members.Health</c>: <c>HasDisabledMember</c> is
    /// health data and is null (absent) otherwise.</param>
    /// <param name="search">The list search, when given: the member each family matched on (if not on its own name or
    /// number).</param>
    public static async Task<IReadOnlyList<BeneficiarySummary>> ToSummariesAsync(
        BeneficiariesDbContext db, IReadOnlyList<Row> rows, bool health, FamilySearch.Pattern? search, CancellationToken ct)
    {
        Guid[] ids = [.. rows.Select(r => r.Id)];
        var links = await db.BeneficiaryCaseTypes
            .Where(l => ids.Contains(l.BeneficiaryId))
            .Join(db.CaseTypes, l => l.CaseTypeId, c => c.Id, (l, c) => new { l.BeneficiaryId, c.Id, c.NameAr })
            .OrderBy(x => x.NameAr).ThenBy(x => x.Id)
            .ToListAsync(ct);
        ILookup<Guid, CaseTypeRef> byBeneficiary = links.ToLookup(x => x.BeneficiaryId, x => new CaseTypeRef(x.Id, x.NameAr));
        Dictionary<Guid, (Guid Id, string Number, string FullNameAr)> matched = search is null || ids.Length == 0
            ? []
            : await FamilySearch.MatchedMembersAsync(db, ids, search, ct);
        return [.. rows.Select(r => new BeneficiarySummary(
            r.Id, r.BeneficiaryNumber, r.FullNameAr, r.Phone, r.SocialStatusId, r.HouseholdSize, r.Address, r.Notes, r.IsActive,
            r.RegisteredOn, [.. byBeneficiary[r.Id]],
            r.PriorityId is Guid pid ? new PriorityRef(pid, r.PriorityNameAr!, r.PriorityRank!.Value, r.PriorityColorToken!) : null,
            r.HeadId is Guid hid ? new FamilyHeadRef(hid, r.HeadNumber!, r.HeadName!, r.HeadNationalId) : null,
            r.MembersCount,
            r.IncomeStatusId is Guid iid ? new IncomeStatusRef(iid, r.IncomeStatusNameAr!) : null,
            r.MonthlyIncome, r.IncomeSources,
            r.MergedIntoId is Guid mid ? new MergedIntoRef(mid, r.MergedIntoNumber!) : null,
            r.HasOrphans, health ? r.HasDisabledMember : null,
            matched.TryGetValue(r.Id, out (Guid Id, string Number, string FullNameAr) m) ? new MatchedMemberRef(m.Id, m.Number, m.FullNameAr) : null))];
    }
}

internal sealed class GetBeneficiariesHandler(BeneficiariesDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetBeneficiariesQuery, IReadOnlyList<BeneficiarySummary>>
{
    public async Task<Result<IReadOnlyList<BeneficiarySummary>>> HandleAsync(GetBeneficiariesQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        if (query.HasDisabledMember is not null && !health)
        {
            return Result.Failure<IReadOnlyList<BeneficiarySummary>>(FamilyErrors.HealthFilterForbidden);
        }

        IQueryable<Beneficiary> beneficiaries = db.Beneficiaries;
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
            beneficiaries = beneficiaries.Where(b => db.BeneficiaryCaseTypes.Any(l => l.BeneficiaryId == b.Id && l.CaseTypeId == caseTypeId));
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
            beneficiaries = beneficiaries.Where(b => db.FamilyMembers.Any(m => m.FamilyId == b.Id && m.Status == MemberStatus.Active && m.IsOrphan) == orphans);
        }

        if (query.HasDisabledMember is bool disabled)
        {
            beneficiaries = beneficiaries.Where(b => db.FamilyMembers.Any(m => m.FamilyId == b.Id && m.Status == MemberStatus.Active && m.HasDisability) == disabled);
        }

        if (query.EducationStatusId is Guid educationStatusId)
        {
            beneficiaries = beneficiaries.Where(b => db.FamilyMembers.Any(m => m.FamilyId == b.Id && m.Status == MemberStatus.Active && m.EducationStatusId == educationStatusId));
        }

        if (query.MergedIntoId is Guid mergedIntoId)
        {
            beneficiaries = beneficiaries.Where(b => b.MergedIntoId == mergedIntoId);
        }

        IQueryable<BeneficiaryReadModel.Row> rows = BeneficiaryReadModel.Rows(db, beneficiaries, query.Sort);

        PagedList<BeneficiaryReadModel.Row> page = await rows.ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging
        IReadOnlyList<BeneficiarySummary> summaries = await BeneficiaryReadModel.ToSummariesAsync(db, page, health, search, ct);
        return Result.Success<IReadOnlyList<BeneficiarySummary>>(new PagedList<BeneficiarySummary>(summaries, page.TotalCount));
    }
}

internal sealed class GetBeneficiaryHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : IQueryHandler<GetBeneficiaryQuery, BeneficiarySummary>
{
    public async Task<Result<BeneficiarySummary>> HandleAsync(GetBeneficiaryQuery query, CancellationToken ct = default)
    {
        List<BeneficiaryReadModel.Row> rows = await BeneficiaryReadModel.Rows(db, db.Beneficiaries.Where(b => b.Id == query.Id)).ToListAsync(ct);
        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        return rows.Count == 0
            ? Result.Failure<BeneficiarySummary>(BeneficiaryErrors.NotFound)
            : Result.Success((await BeneficiaryReadModel.ToSummariesAsync(db, rows, health, null, ct))[0]);
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list. BS-A2: the one sort key.</summary>
internal sealed class GetBeneficiariesPagingValidator : AbstractValidator<GetBeneficiariesQuery>
{
    public GetBeneficiariesPagingValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        RuleFor(q => q.Sort).Must(s => s is null or BeneficiaryReadModel.SortByPriorityRank or BeneficiaryReadModel.SortByMembersCount)
            .WithMessage("الترتيب المتاح: priorityRank أو membersCount.");
    }
}
