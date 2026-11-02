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
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>Inventory.Beneficiaries.View. Waiting families (status Waiting), people (IsWaiting) and need lines (Waiting),
/// by priority then longest waiting first (ERD rule 12); sensitive lines need Health. Lists of this size are read whole and paged in memory.</summary>
internal sealed class GetWaitingListHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetWaitingListQuery, IReadOnlyList<WaitingItem>>
{
    public async Task<Result<IReadOnlyList<WaitingItem>>> HandleAsync(GetWaitingListQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasHealth();
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        (List<WaitingItem> items, int total) = await WaitingList.ReadAsync(db, query, health, today, ct);
        return new PagedList<WaitingItem>(items, total);
    }
}

/// <summary>FC A3 (plan §4) - FC-FIX-2 (Part B): the search, the order and the page are SQL (one count + one page query per
/// kind), never the whole list read and cut in memory. Order: the family's priority rank (none last), then the oldest, then
/// the number; a line list orders by the line's own priority first. The search (escaped, <c>ILIKE</c>) matches the family's
/// name or number, the person's name, or the need number.</summary>
internal static class WaitingList
{
    // IDE0031 suggests p?.Rank - not allowed in an expression tree (EF translates these selects).
#pragma warning disable IDE0031
    public static async Task<(List<WaitingItem> Items, int Total)> ReadAsync(
        BeneficiariesDbContext db, GetWaitingListQuery query, bool health, DateOnly today, CancellationToken ct)
    {
        int Days(DateOnly? since) => since is DateOnly s ? Math.Max(0, today.DayNumber - s.DayNumber) : 0;
        string? like = LikePattern.Contains(query.SearchText);
        int? skip = query.Page is int page ? page * (query.PageSize ?? 50) : null;
        int take = query.PageSize ?? 50;
        switch (query.Kind)
        {
            case "family":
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
                    return ([.. list.Select(f => new WaitingItem("family", f.Id, f.FamilyNumber, f.NameAr, null, null, null, null, null, null,
                    f.StatusSince, f.StatusReason, Days(f.StatusSince), f.P))], total);
                }

            case "beneficiary":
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
                    return ([.. list.Select(p => new WaitingItem("beneficiary", p.Id, p.FamilyNumber, p.NameAr, p.PersonId, p.FullNameAr, null, null, null, null,
                    p.WaitingSince, p.WaitingReason, Days(p.WaitingSince), p.P))], total);
                }

            default:
                {
                    IQueryable<Guid> sensitive = SensitiveNeeds.NeedIds(db);
                    var rows = from l in db.NeedLines
                               join n in db.Needs on l.NeedId equals n.Id
                               join f in db.Families on n.FamilyId equals f.Id
                               join p in db.BeneficiaryPriorities on f.PriorityId equals p.Id into pj
                               from p in pj.DefaultIfEmpty()
                               join b in db.Beneficiaries on n.BeneficiaryId equals b.Id into bj
                               from b in bj.DefaultIfEmpty()
                               where l.Status == NeedLineStatus.Waiting && (health || !sensitive.Contains(n.Id))
                               select new { l, n, f, p, b };
                    if (like is not null)
                    {
                        rows = rows.Where(x => EF.Functions.ILike(x.f.NameAr, like, LikePattern.EscapeChar) || EF.Functions.ILike(x.f.FamilyNumber, like, LikePattern.EscapeChar)
                            || x.b != null && EF.Functions.ILike(x.b.FullNameAr, like, LikePattern.EscapeChar)
                            || EF.Functions.ILike(x.n.NeedNumber, like, LikePattern.EscapeChar));
                    }

                    int total = await rows.CountAsync(ct);
                    var ordered = rows.OrderBy(x => x.l.Priority).ThenBy(x => x.l.StatusDate).ThenBy(x => x.n.NeedNumber).ThenBy(x => x.l.Id);
                    var list = await (skip is int s ? ordered.Skip(s).Take(take) : ordered)
                        .Select(x => new
                        {
                            x.f.Id,
                            x.f.FamilyNumber,
                            x.f.NameAr,
                            x.n.BeneficiaryId,
                            PersonName = x.b != null ? x.b.FullNameAr : null,
                            NeedId = x.n.Id,
                            x.n.NeedNumber,
                            LineId = x.l.Id,
                            x.l.CategoryId,
                            x.l.StatusDate,
                            x.l.StatusNote,
                            x.l.Priority,
                            P = x.p == null ? null : new PriorityRef(x.p.Id, x.p.NameAr, x.p.Rank, x.p.ColorToken),
                        })
                        .ToListAsync(ct);
                    NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
                    return ([.. list.Select(l => new WaitingItem("line", l.Id, l.FamilyNumber, l.NameAr, l.BeneficiaryId, l.PersonName, l.NeedId, l.LineId,
                    l.NeedNumber, tree.Path(l.CategoryId), l.StatusDate, l.StatusNote, Days(l.StatusDate), l.P, l.Priority.ToString()))], total);
                }
        }
    }
#pragma warning restore IDE0031
}

internal sealed class GetWaitingListValidator : AbstractValidator<GetWaitingListQuery>
{
    public GetWaitingListValidator()
    {
        RuleFor(q => q.Kind).Must(k => k is "family" or "beneficiary" or "line").WithMessage("النوع: family أو beneficiary أو line.");
        RuleFor(q => q.Page).GreaterThanOrEqualTo(0).When(q => q.Page is not null);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 500).When(q => q.PageSize is not null);
    }
}

internal sealed class GetWaitingCountsHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : IQueryHandler<GetWaitingCountsQuery, WaitingCounts>
{
    public async Task<Result<WaitingCounts>> HandleAsync(GetWaitingCountsQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasHealth();
        int families = await db.Families.CountAsync(f => f.Status == FamilyStatus.Waiting, ct);
        int people = await db.Beneficiaries.CountAsync(b => b.IsWaiting, ct);
        IQueryable<Guid> sensitive = SensitiveNeeds.NeedIds(db);
        int lines = await db.NeedLines.CountAsync(l => l.Status == NeedLineStatus.Waiting && (health || !sensitive.Contains(l.NeedId)), ct);
        return new WaitingCounts(families, people, lines, families + people + lines);
    }
}
