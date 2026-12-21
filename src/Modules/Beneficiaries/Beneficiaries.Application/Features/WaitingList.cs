using System.Text.Json;
using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Beneficiaries.Infrastructure.Attachments;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Web.Files;
using FluentValidation;
using Inventory.Contracts.Needs;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>Inventory.Beneficiaries.View. Waiting families (status Waiting), people (IsWaiting) and, NWF (Q1), Draft
/// inventory needs that are «غير متاح», by priority then longest waiting first (ERD rule 12); sensitive needs need Health. Lists of this size are read whole and paged in memory.</summary>
internal sealed class GetWaitingListHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, INeedSupplyReader supply)
    : IQueryHandler<GetWaitingListQuery, IReadOnlyList<WaitingItem>>
{
    public async Task<Result<IReadOnlyList<WaitingItem>>> HandleAsync(GetWaitingListQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasHealth();
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        (List<WaitingItem> items, int total) = await WaitingList.ReadAsync(db, supply, query, health, today, ct);
        return new PagedList<WaitingItem>(items, total);
    }
}

/// <summary>FC A3 (plan §4) - FC-FIX-2 (Part B): the search, the order and the page are SQL (one count + one page query per
/// kind), never the whole list read and cut in memory. Order: the family's priority rank (none last), then the oldest, then
/// the number; the need list orders by the need's own priority first. The search (escaped, <c>ILIKE</c>) matches the family's
/// name or number, the person's name, or the need number.</summary>
internal static class WaitingList
{
    // IDE0031 suggests p?.Rank - not allowed in an expression tree (EF translates these selects).
#pragma warning disable IDE0031
    public static async Task<(List<WaitingItem> Items, int Total)> ReadAsync(
        BeneficiariesDbContext db, INeedSupplyReader supply, GetWaitingListQuery query, bool health, DateOnly today, CancellationToken ct)
    {
        int Days(DateOnly? since) => since is DateOnly s ? Math.Max(0, today.DayNumber - s.DayNumber) : 0;
        string? like = LikePattern.Contains(query.SearchText);
        int? skip = query.Page is int page ? page * (query.PageSize ?? 20) : null;
        int take = query.PageSize ?? 20;
        switch (query.Kind)
        {
            case WaitingKinds.Family:
                {
                    var rows = from f in db.Families
                               join p in db.BeneficiaryPriorities on f.PriorityId equals p.Id into pj
                               from p in pj.DefaultIfEmpty()
                               where f.Status == FamilyStatus.Waiting
                               select new { f, p };
                    if (like is not null)
                    {
                        rows = rows.Where(x => EF.Functions.ILike(x.f.NameAr, like, LikePattern.EscapeChar) || EF.Functions.ILike(x.f.FamilyNumber, like, LikePattern.EscapeChar));
                    }

                    int total = await rows.CountAsync(ct);
                    var ordered = rows.OrderBy(x => x.p == null).ThenBy(x => x.p.Rank).ThenBy(x => x.f.StatusSince != null).ThenBy(x => x.f.StatusSince)
                        .ThenBy(x => x.f.FamilyNumber);
                    var list = await (skip is int s ? ordered.Skip(s).Take(take) : ordered)
                        .Select(x => new { x.f.Id, x.f.FamilyNumber, x.f.NameAr, x.f.StatusSince, x.f.StatusReason, P = x.p == null ? null : new PriorityRef(x.p.Id, x.p.NameAr, x.p.Rank, x.p.ColorToken) })
                        .ToListAsync(ct);
                    return ([.. list.Select(f => new WaitingItem(WaitingKinds.Family, f.Id, f.FamilyNumber, f.NameAr, null, null, null, null, null,
                    f.StatusSince, f.StatusReason, Days(f.StatusSince), f.P))], total);
                }

            case WaitingKinds.Beneficiary:
                {
                    var rows = from b in db.Beneficiaries
                               join f in db.Families on b.FamilyId equals f.Id
                               join p in db.BeneficiaryPriorities on f.PriorityId equals p.Id into pj
                               from p in pj.DefaultIfEmpty()
                               where b.IsWaiting
                               select new { b, f, p };
                    if (like is not null)
                    {
                        rows = rows.Where(x => EF.Functions.ILike(x.f.NameAr, like, LikePattern.EscapeChar) || EF.Functions.ILike(x.f.FamilyNumber, like, LikePattern.EscapeChar)
                            || EF.Functions.ILike(x.b.FullNameAr, like, LikePattern.EscapeChar));
                    }

                    int total = await rows.CountAsync(ct);
                    var ordered = rows.OrderBy(x => x.p == null).ThenBy(x => x.p.Rank).ThenBy(x => x.b.WaitingSince != null).ThenBy(x => x.b.WaitingSince)
                        .ThenBy(x => x.f.FamilyNumber).ThenBy(x => x.b.BeneficiaryNumber);
                    var list = await (skip is int s ? ordered.Skip(s).Take(take) : ordered)
                        .Select(x => new { x.f.Id, x.f.FamilyNumber, x.f.NameAr, PersonId = x.b.Id, x.b.FullNameAr, x.b.WaitingSince, x.b.WaitingReason, P = x.p == null ? null : new PriorityRef(x.p.Id, x.p.NameAr, x.p.Rank, x.p.ColorToken) })
                        .ToListAsync(ct);
                    return ([.. list.Select(p => new WaitingItem(WaitingKinds.Beneficiary, p.Id, p.FamilyNumber, p.NameAr, p.PersonId, p.FullNameAr, null, null, null,
                    p.WaitingSince, p.WaitingReason, Days(p.WaitingSince), p.P))], total);
                }

            default:
                {
                    (List<NeedWaitingRow> rows, int total) = await NeedWaitingList.ReadAsync(db, supply, health, like, skip, take, ct);
                    return ([.. rows.Select(r => new WaitingItem(
                        WaitingKinds.Need, r.FamilyId, r.FamilyNumber, r.FamilyNameAr, r.BeneficiaryId, r.BeneficiaryNameAr, r.NeedId,
                        r.NeedNumber, r.CategoryAr, r.CreatedOn, null, Days(r.CreatedOn), r.FamilyPriority, r.Priority))], total);
                }
        }
    }
#pragma warning restore IDE0031
}

/// <summary>NWF (Q1): the third waiting kind - Draft inventory needs tagged «غير متاح» (D6: partial stock counts as
/// unavailable; D7: every warehouse counts). Availability is live (no stock is reserved, D8), so it can't be a SQL filter:
/// the candidates are read and classified in one <see cref="INeedSupplyReader.ClassifyAsync"/> call (N2), the unavailable
/// ones kept, then paged in the dashboard order.</summary>
internal static class NeedWaitingList
{
    public static async Task<(List<NeedWaitingRow> Rows, int Total)> ReadAsync(
        BeneficiariesDbContext db, INeedSupplyReader supply, bool health, string? like, int? skip, int take, CancellationToken ct)
    {
        IQueryable<Need> candidates = Candidates(db, health);
        if (like is not null)
        {
            candidates = candidates.Where(n => EF.Functions.ILike(n.Number, like, LikePattern.EscapeChar)
                || db.Families.Any(f => f.Id == n.FamilyId && (EF.Functions.ILike(f.NameAr, like, LikePattern.EscapeChar) || EF.Functions.ILike(f.FamilyNumber, like, LikePattern.EscapeChar)))
                || db.Beneficiaries.Any(b => b.Id == n.BeneficiaryId && EF.Functions.ILike(b.FullNameAr, like, LikePattern.EscapeChar)));
        }

        IReadOnlySet<Guid> unavailable = await UnavailableAsync(supply, candidates, ct);
        if (unavailable.Count == 0)
        {
            return ([], 0);
        }

        Guid[] ids = [.. unavailable];
        IQueryable<NeedWaitingRow> rows = Rows(db, db.Needs.Where(n => ids.Contains(n.Id)));
        List<NeedWaitingRow> page = await (skip is int s ? rows.Skip(s).Take(take) : rows).ToListAsync(ct);
        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
        return ([.. page.Select(r => r with { CategoryAr = tree.Path(r.CategoryId) })], ids.Length);
    }

    public static async Task<int> CountAsync(BeneficiariesDbContext db, INeedSupplyReader supply, bool health, CancellationToken ct) =>
        (await UnavailableAsync(supply, Candidates(db, health), ct)).Count;

    private static IQueryable<Need> Candidates(BeneficiariesDbContext db, bool health) =>
        db.Needs.Where(n => n.Status == NeedStatus.Draft && (n.Kind == NeedKind.Issue || n.Kind == NeedKind.Lending)
            && (health || !SensitiveNeeds.CategoryIds(db).Contains(n.CategoryId)));

    /// <summary>One <see cref="INeedSupplyReader.ClassifyAsync"/> call for every candidate: free quantity (units for a
    /// lending) per item across all warehouses vs the need's quantity; a need with a live document is not «غير متاح».</summary>
    private static async Task<IReadOnlySet<Guid>> UnavailableAsync(INeedSupplyReader supply, IQueryable<Need> candidates, CancellationToken ct)
    {
        List<Need> rows = await candidates.AsNoTracking().ToListAsync(ct);
        return rows.Count == 0 ? new HashSet<Guid>() : (await Needs.NeedView.ClassifyAsync(supply, rows, ct)).Unavailable;
    }

    // IDE0031 suggests b?.FullNameAr - not allowed in an expression tree (EF translates this select).
#pragma warning disable IDE0031
    // The dashboard order (D8): priority, then the oldest, then the id.
    private static IQueryable<NeedWaitingRow> Rows(BeneficiariesDbContext db, IQueryable<Need> needs) =>
        from n in needs.OrderBy(n => n.Priority).ThenBy(n => n.CreatedAtUtc).ThenBy(n => n.Id)
        join f in db.Families on n.FamilyId equals f.Id
        join p in db.BeneficiaryPriorities on f.PriorityId equals p.Id into pj
        from p in pj.DefaultIfEmpty()
        join b in db.Beneficiaries on n.BeneficiaryId equals b.Id into bj
        from b in bj.DefaultIfEmpty()
        select new NeedWaitingRow(
            f.Id, f.FamilyNumber, f.NameAr, n.BeneficiaryId, b == null ? null : b.FullNameAr, n.Id, n.Number, n.CategoryId, null,
            DateOnly.FromDateTime(n.CreatedAtUtc), p == null ? null : new PriorityRef(p.Id, p.NameAr, p.Rank, p.ColorToken),
            n.Priority.ToString());
#pragma warning restore IDE0031
}

internal sealed record NeedWaitingRow(
    Guid FamilyId, string FamilyNumber, string FamilyNameAr, Guid? BeneficiaryId, string? BeneficiaryNameAr, Guid NeedId,
    string NeedNumber, Guid CategoryId, string? CategoryAr, DateOnly CreatedOn, PriorityRef? FamilyPriority, string Priority);

internal sealed class GetWaitingListValidator : AbstractValidator<GetWaitingListQuery>
{
    public GetWaitingListValidator()
    {
        RuleFor(q => q.Kind).Must(k => k is WaitingKinds.Family or WaitingKinds.Beneficiary or WaitingKinds.Need).WithMessage("النوع: family أو beneficiary أو need.");
        RuleFor(q => q.Page).GreaterThanOrEqualTo(0).When(q => q.Page is not null);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 500).When(q => q.PageSize is not null);
    }
}

internal sealed class GetWaitingCountsHandler(BeneficiariesDbContext db, ICurrentUser currentUser, INeedSupplyReader supply) : IQueryHandler<GetWaitingCountsQuery, WaitingCounts>
{
    public async Task<Result<WaitingCounts>> HandleAsync(GetWaitingCountsQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasHealth();
        int families = await db.Families.CountAsync(f => f.Status == FamilyStatus.Waiting, ct);
        int people = await db.Beneficiaries.CountAsync(b => b.IsWaiting, ct);
        int needs = await NeedWaitingList.CountAsync(db, supply, health, ct);
        return new WaitingCounts(families, people, needs, families + people + needs);
    }
}
