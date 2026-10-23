using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>BS-A2: the one read shape of a beneficiary (list and detail). The page's rows are read first (with the
/// priority, a left join), then their case types in ONE query - a fixed number of commands whatever the page size.</summary>
internal static class BeneficiaryReadModel
{
    internal sealed record Row(
        Guid Id, string BeneficiaryNumber, string FullNameAr, string? NationalId, DateOnly? DateOfBirth, string? Phone,
        Guid SocialStatusId, int? HouseholdSize, string? Address, string? Notes, bool IsActive, DateOnly RegisteredOn,
        Guid? PriorityId, string? PriorityNameAr, int? PriorityRank, string? PriorityColorToken);

    /// <summary>The page rows, ordered on the raw join BEFORE the projection - ordering a <see cref="Row"/> record does not
    /// translate (the H17/N9 trap). <paramref name="byPriorityRank"/>: rank ascending, no priority last, then the number.</summary>
    // IDE0031 suggests p?.NameAr - not allowed in an expression tree (EF translates this select).
#pragma warning disable IDE0031
    public static IQueryable<Row> Rows(BeneficiariesDbContext db, IQueryable<Beneficiary> beneficiaries, bool byPriorityRank = false)
    {
        var joined =
            from b in beneficiaries
            join p in db.BeneficiaryPriorities on b.PriorityId equals p.Id into pj
            from p in pj.DefaultIfEmpty()
            select new { b, p };
        joined = byPriorityRank
            ? joined.OrderBy(x => x.p == null).ThenBy(x => x.p.Rank).ThenBy(x => x.b.BeneficiaryNumber)
            : joined.OrderBy(x => x.b.BeneficiaryNumber);
        // FAM-A1: the national id and date of birth are the active head member's now (the A2 contract replaces them).
        return joined.Select(x => new Row(
            x.b.Id, x.b.BeneficiaryNumber, x.b.FullNameAr,
            db.FamilyMembers.Where(m => m.FamilyId == x.b.Id && m.IsHead && m.Status == MemberStatus.Active).Select(m => m.NationalId).FirstOrDefault(),
            db.FamilyMembers.Where(m => m.FamilyId == x.b.Id && m.IsHead && m.Status == MemberStatus.Active).Select(m => m.DateOfBirth).FirstOrDefault(),
            x.b.Phone, x.b.SocialStatusId, x.b.HouseholdSize,
            x.b.Address, x.b.Notes, x.b.IsActive, x.b.RegisteredOn, x.b.PriorityId, x.p != null ? x.p.NameAr : null,
            x.p != null ? (int?)x.p.Rank : null, x.p != null ? x.p.ColorToken : null));
    }
#pragma warning restore IDE0031

    public static async Task<IReadOnlyList<BeneficiarySummary>> ToSummariesAsync(BeneficiariesDbContext db, IReadOnlyList<Row> rows, CancellationToken ct)
    {
        Guid[] ids = [.. rows.Select(r => r.Id)];
        var links = await db.BeneficiaryCaseTypes
            .Where(l => ids.Contains(l.BeneficiaryId))
            .Join(db.CaseTypes, l => l.CaseTypeId, c => c.Id, (l, c) => new { l.BeneficiaryId, c.Id, c.NameAr })
            .OrderBy(x => x.NameAr).ThenBy(x => x.Id)
            .ToListAsync(ct);
        ILookup<Guid, CaseTypeRef> byBeneficiary = links.ToLookup(x => x.BeneficiaryId, x => new CaseTypeRef(x.Id, x.NameAr));
        return [.. rows.Select(r => new BeneficiarySummary(
            r.Id, r.BeneficiaryNumber, r.FullNameAr, r.NationalId, r.DateOfBirth, r.Phone, r.SocialStatusId, r.HouseholdSize,
            r.Address, r.Notes, r.IsActive, r.RegisteredOn, [.. byBeneficiary[r.Id]],
            r.PriorityId is Guid pid ? new PriorityRef(pid, r.PriorityNameAr!, r.PriorityRank!.Value, r.PriorityColorToken!) : null))];
    }
}

internal sealed class GetBeneficiariesHandler(BeneficiariesDbContext db) : IQueryHandler<GetBeneficiariesQuery, IReadOnlyList<BeneficiarySummary>>
{
    public const string SortByPriorityRank = "priorityRank";

    public async Task<Result<IReadOnlyList<BeneficiarySummary>>> HandleAsync(GetBeneficiariesQuery query, CancellationToken ct = default)
    {
        IQueryable<Beneficiary> beneficiaries = db.Beneficiaries;
        if (!query.IncludeInactive)
        {
            beneficiaries = beneficiaries.Where(b => b.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            // RV3 (INV-F14): escaped like every other search (B1's LikePattern) - % and _ were wildcards.
            string search = LikePattern.Contains(query.SearchText)!;
            beneficiaries = beneficiaries.Where(b =>
                EF.Functions.ILike(b.FullNameAr, search, LikePattern.EscapeChar)
                || EF.Functions.ILike(b.BeneficiaryNumber, search, LikePattern.EscapeChar)
                || db.FamilyMembers.Any(m => m.FamilyId == b.Id && m.NationalId != null && EF.Functions.ILike(m.NationalId, search, LikePattern.EscapeChar)));
        }

        // BS-A2: any match among the beneficiary's case types; the priority filter.
        if (query.CaseTypeId is Guid caseTypeId)
        {
            beneficiaries = beneficiaries.Where(b => db.BeneficiaryCaseTypes.Any(l => l.BeneficiaryId == b.Id && l.CaseTypeId == caseTypeId));
        }

        if (query.PriorityId is Guid priorityId)
        {
            beneficiaries = beneficiaries.Where(b => b.PriorityId == priorityId);
        }

        IQueryable<BeneficiaryReadModel.Row> rows = BeneficiaryReadModel.Rows(db, beneficiaries, query.Sort == SortByPriorityRank);

        PagedList<BeneficiaryReadModel.Row> page = await rows.ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging
        IReadOnlyList<BeneficiarySummary> summaries = await BeneficiaryReadModel.ToSummariesAsync(db, page, ct);
        return Result.Success<IReadOnlyList<BeneficiarySummary>>(new PagedList<BeneficiarySummary>(summaries, page.TotalCount));
    }
}

internal sealed class GetBeneficiaryHandler(BeneficiariesDbContext db) : IQueryHandler<GetBeneficiaryQuery, BeneficiarySummary>
{
    public async Task<Result<BeneficiarySummary>> HandleAsync(GetBeneficiaryQuery query, CancellationToken ct = default)
    {
        List<BeneficiaryReadModel.Row> rows = await BeneficiaryReadModel.Rows(db, db.Beneficiaries.Where(b => b.Id == query.Id)).ToListAsync(ct);
        return rows.Count == 0
            ? Result.Failure<BeneficiarySummary>(BeneficiaryErrors.NotFound)
            : Result.Success((await BeneficiaryReadModel.ToSummariesAsync(db, rows, ct))[0]);
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list. BS-A2: the one sort key.</summary>
internal sealed class GetBeneficiariesPagingValidator : AbstractValidator<GetBeneficiariesQuery>
{
    public GetBeneficiariesPagingValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        RuleFor(q => q.Sort).Must(s => s is null || s == GetBeneficiariesHandler.SortByPriorityRank)
            .WithMessage("الترتيب المتاح: priorityRank.");
    }
}
