using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using Finance.Contracts.Needs;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Needs;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>NWF N4 (04 "Beneficiaries", 06 "Tags at scale"): the one builder behind <c>GET /api/needs</c>, its facets and
/// the «أصبح متاحًا» band, so the list and the tiles can never read the same filters two ways. Every filter runs on the raw
/// <see cref="Need"/> rows, before any projection (the EF trap); health needs are dropped first (F4). A tag filter is
/// resolved from ONE <see cref="INeedSupplyReader.ClassifyAsync"/> call (and one Finance expense-state read) over the
/// filtered candidates, and the resulting ids go back to the raw query as one array parameter (<c>= ANY(@ids)</c>).</summary>
internal static class NeedBoardQuery
{
    public static readonly string[] Kinds = [NeedKindNames.Issue, NeedKindNames.Lending, NeedKindNames.Finance, NeedInputKinds.Inventory];

    public static readonly string[] Statuses =
        [NeedStatusNames.Draft, NeedStatusNames.Completed, NeedStatusNames.Cancelled, NeedStatusNames.Reversed, NeedStatusNames.Returned];

    public static readonly string[] Tags =
    [
        NeedTagNames.Available, NeedTagNames.Unavailable, NeedTagNames.Buying, NeedTagNames.Incomplete, NeedTagNames.AwaitingCompletion,
        NeedTagNames.PartlyReturned,
    ];

    public static readonly string[] Turns = [NeedTurnNames.Now, NeedTurnNames.Step, NeedTurnNames.Other, NeedTurnNames.Done];

    public static readonly string[] Priorities = [nameof(NeedPriority.Urgent), nameof(NeedPriority.Normal)];

    /// <summary>The filtered needs, unordered. <paramref name="withStatus"/> false leaves the status filter out (the facets
    /// count every status). The values were checked by <see cref="NeedBoardFilterValidator"/>.</summary>
    public static IQueryable<Need> Filter(BeneficiariesDbContext db, NeedBoardFilter f, bool health, bool withStatus)
    {
        IQueryable<Need> q = NeedView.Visible(db, db.Needs, health);
        if (f.FamilyId is Guid family)
        {
            q = q.Where(n => n.FamilyId == family);
        }

        if (f.BeneficiaryId is Guid person)
        {
            q = q.Where(n => n.BeneficiaryId == person);
        }

        if (f.ItemId is Guid item)
        {
            q = q.Where(n => n.ItemId == item);
        }

        if (f.Kind is string kind)
        {
            if (string.Equals(kind, NeedInputKinds.Inventory, StringComparison.OrdinalIgnoreCase))
            {
                q = q.Where(n => n.Kind == NeedKind.Issue || n.Kind == NeedKind.Lending);
            }
            else if (Enum.TryParse(kind, true, out NeedKind k))
            {
                q = q.Where(n => n.Kind == k);
            }
        }

        if (withStatus && f.Status is not null && Enum.TryParse(f.Status, true, out NeedStatus status))
        {
            q = q.Where(n => n.Status == status);
        }

        if (f.Priority is not null && Enum.TryParse(f.Priority, true, out NeedPriority priority))
        {
            q = q.Where(n => n.Priority == priority);
        }

        if (f.From is DateOnly from)
        {
            DateTime start = OrganizationCalendar.LocalDayStartUtc(from);
            q = q.Where(n => n.CreatedAtUtc >= start);
        }

        if (f.To is DateOnly to)
        {
            DateTime end = OrganizationCalendar.LocalDayStartUtc(to.AddDays(1));
            q = q.Where(n => n.CreatedAtUtc < end);
        }

        if (LikePattern.Contains(f.Search) is string like)
        {
            q = q.Where(n => EF.Functions.ILike(n.Number, like, LikePattern.EscapeChar)
                || db.Families.Any(x => x.Id == n.FamilyId
                    && (EF.Functions.ILike(x.NameAr, like, LikePattern.EscapeChar) || EF.Functions.ILike(x.FamilyNumber, like, LikePattern.EscapeChar)))
                || db.Beneficiaries.Any(b => b.Id == n.BeneficiaryId && EF.Functions.ILike(b.FullNameAr, like, LikePattern.EscapeChar)));
        }

        return q;
    }

    /// <summary>The board order (D8): priority, then the oldest, then the id (unique, so paging is stable).</summary>
    public static IOrderedQueryable<Need> Ordered(IQueryable<Need> q) =>
        q.OrderBy(n => n.Priority).ThenBy(n => n.CreatedAtUtc).ThenBy(n => n.Id);

    /// <summary>The finished needs: the newest first.</summary>
    public static IOrderedQueryable<Need> NewestFirst(IQueryable<Need> q) =>
        q.OrderByDescending(n => n.StatusDate).ThenByDescending(n => n.CreatedAtUtc).ThenBy(n => n.Id);

    /// <summary>The live tags of every candidate in <paramref name="q"/> - the Draft needs and the Completed lendings (their
    /// return state) - and whose turn each Draft is for <paramref name="caller"/>, from one classify call and one Finance read,
    /// whatever the count.</summary>
    public static async Task<NeedTagSets> TagSetsAsync(
        IQueryable<Need> q, INeedSupplyReader supply, INeedExpenseReader expenses, NeedCaller caller, CancellationToken ct)
    {
        List<Need> rows = await q.Where(n => n.Status == NeedStatus.Draft || n.Kind == NeedKind.Lending && n.Status == NeedStatus.Completed)
            .AsNoTracking().ToListAsync(ct);
        NeedSupplyClasses classes = await NeedView.ClassifyAsync(supply, rows, ct);
        IReadOnlySet<Guid> financeDrafts = await NeedView.FinanceDraftsAsync(expenses, rows, ct);
        Dictionary<string, HashSet<Guid>> all = Tags.ToDictionary(t => t, _ => new HashSet<Guid>(), StringComparer.Ordinal);
        Dictionary<string, int> draft = Tags.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);
        Dictionary<string, HashSet<Guid>> turns = Turns.ToDictionary(t => t, _ => new HashSet<Guid>(), StringComparer.Ordinal);
        foreach (Need n in rows)
        {
            if (n.IsDraft)
            {
                turns[NeedTurns.Of(n, NeedView.State(n, classes, financeDrafts), caller).Turn.ToString()].Add(n.Id);
            }

            foreach (string tag in NeedView.Tags(n, NeedReadiness.Missing(n), classes, financeDrafts))
            {
                all[tag].Add(n.Id);
                if (n.IsDraft)
                {
                    draft[tag]++;
                }
            }
        }

        return new NeedTagSets(all, draft, turns);
    }

    /// <summary>Paged in the board order, then projected - one projection for the page whatever its size.</summary>
    public static async Task<PagedList<NeedDto>> PageAsync(
        NeedView view, IQueryable<Need> q, int? page, int? pageSize, bool health, bool money, NeedCaller caller, CancellationToken ct,
        bool newestFirst = false)
    {
        PagedList<Need> rows = await (newestFirst ? NewestFirst(q.AsNoTracking()) : Ordered(q.AsNoTracking())).ToPagedListAsync(page, pageSize, ct);
        List<NeedDto> dtos = await view.ProjectAsync([.. rows], health, money, ct, caller);
        return new PagedList<NeedDto>(dtos, rows.TotalCount);
    }
}

/// <summary>Each tag's need ids (every candidate), its count among the Draft needs (the tiles), and each turn's Draft needs.</summary>
internal sealed record NeedTagSets(IReadOnlyDictionary<string, HashSet<Guid>> Ids, IReadOnlyDictionary<string, int> DraftCounts,
    IReadOnlyDictionary<string, HashSet<Guid>> Turns);

/// <summary>The board filters, checked server-side with Arabic messages (a value outside the lists is a 400).</summary>
internal sealed class NeedBoardFilterValidator : AbstractValidator<NeedBoardFilter>
{
    public NeedBoardFilterValidator()
    {
        RuleFor(f => f.Kind).Must(k => k is null || NeedBoardQuery.Kinds.Contains(k, StringComparer.OrdinalIgnoreCase))
            .WithMessage("النوع: Issue أو Lending أو Finance أو Inventory.");
        RuleFor(f => f.Status).Must(s => s is null || NeedBoardQuery.Statuses.Contains(s, StringComparer.OrdinalIgnoreCase))
            .WithMessage("الحالة غير معروفة.");
        RuleFor(f => f.Tag).Must(t => t is null || NeedBoardQuery.Tags.Contains(t, StringComparer.OrdinalIgnoreCase))
            .WithMessage("الوسم غير معروف.");
        RuleFor(f => f.Priority).Must(p => p is null || NeedBoardQuery.Priorities.Contains(p, StringComparer.OrdinalIgnoreCase))
            .WithMessage("الأولوية: Urgent أو Normal.");
        RuleFor(f => f.Turn).Must(t => t is null || NeedBoardQuery.Turns.Contains(t, StringComparer.OrdinalIgnoreCase))
            .WithMessage("القائمة: Now أو Step أو Other أو Done.");
        RuleFor(f => f.Search).MaximumLength(100).WithMessage("نص البحث طويل جدًا (100 حرف على الأكثر).");
        RuleFor(f => f).Must(f => f.From is null || f.To is null || f.From <= f.To).WithName("From")
            .WithMessage("تاريخ البداية يجب ألا يكون بعد تاريخ النهاية.");
    }
}

internal sealed class GetNeedsValidator : AbstractValidator<GetNeedsQuery>
{
    public GetNeedsValidator()
    {
        RuleFor(q => q.Filter).NotNull().SetValidator(new NeedBoardFilterValidator());
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

internal sealed class GetNeedFacetsValidator : AbstractValidator<GetNeedFacetsQuery>
{
    public GetNeedFacetsValidator() => RuleFor(q => q.Filter).NotNull().SetValidator(new NeedBoardFilterValidator());
}

internal sealed class GetNeedsBecameAvailableValidator : AbstractValidator<GetNeedsBecameAvailableQuery>
{
    public GetNeedsBecameAvailableValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}

/// <summary>Inventory.Beneficiaries.View, or Needs.ViewMoney (money needs only). <c>GET /api/needs</c>: the dashboard list (04).</summary>
internal sealed class GetNeedsHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IProductDirectory products, INeedSupplyReader supply, INeedExpenseReader expenses)
    : IQueryHandler<GetNeedsQuery, IReadOnlyList<NeedDto>>
{
    public async Task<Result<IReadOnlyList<NeedDto>>> HandleAsync(GetNeedsQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasHealth();
        IQueryable<Need> q = NeedView.Readable(NeedBoardQuery.Filter(db, query.Filter, health, withStatus: true), currentUser);
        NeedCaller caller = NeedView.Caller(currentUser);
        bool done = string.Equals(query.Filter.Turn, NeedTurnNames.Done, StringComparison.OrdinalIgnoreCase);
        if (done)
        {
            q = q.Where(n => n.Status != NeedStatus.Draft);
        }

        string? turn = done ? null : query.Filter.Turn;
        if (query.Filter.Tag is not null || turn is not null)
        {
            NeedTagSets sets = await NeedBoardQuery.TagSetsAsync(q, supply, expenses, caller, ct);
            if (query.Filter.Tag is string tag)
            {
                Guid[] ids = [.. sets.Ids[NeedBoardQuery.Tags.First(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase))]];
                q = q.Where(n => ids.Contains(n.Id));
            }

            if (turn is not null)
            {
                Guid[] ids = [.. sets.Turns[NeedBoardQuery.Turns.First(t => string.Equals(t, turn, StringComparison.OrdinalIgnoreCase))]];
                q = q.Where(n => ids.Contains(n.Id));
            }
        }

        return await NeedBoardQuery.PageAsync(
            new NeedView(db, products, supply, expenses), q, query.Page, query.PageSize, health, NeedView.CanSeeMoney(currentUser), caller, ct,
            newestFirst: done);
    }
}

/// <summary>Inventory.Beneficiaries.View, or Needs.ViewMoney (money needs only). <c>GET /api/needs/facets</c>: the tiles and the status chips (04).</summary>
internal sealed class GetNeedFacetsHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, INeedSupplyReader supply, INeedExpenseReader expenses, TimeProvider timeProvider)
    : IQueryHandler<GetNeedFacetsQuery, NeedFacets>
{
    public async Task<Result<NeedFacets>> HandleAsync(GetNeedFacetsQuery query, CancellationToken ct = default)
    {
        IQueryable<Need> q = NeedView.Readable(NeedBoardQuery.Filter(db, query.Filter, currentUser.HasHealth(), withStatus: false), currentUser);
        var groups = await q.GroupBy(n => n.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        Dictionary<string, int> byStatus = NeedBoardQuery.Statuses.ToDictionary(s => s, _ => 0, StringComparer.Ordinal);
        foreach (var g in groups)
        {
            byStatus[g.Status.ToString()] = g.Count;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        DateOnly nextMonth = monthStart.AddMonths(1);
        int completedThisMonth = await q.CountAsync(n => n.Status == NeedStatus.Completed && n.StatusDate >= monthStart && n.StatusDate < nextMonth, ct);
        NeedTagSets sets = await NeedBoardQuery.TagSetsAsync(q, supply, expenses, NeedView.Caller(currentUser), ct);
        IReadOnlyDictionary<string, int> d = sets.DraftCounts;
        int total = byStatus.Values.Sum();
        Dictionary<string, int> byTurn = NeedBoardQuery.Turns.ToDictionary(t => t, t => sets.Turns[t].Count, StringComparer.Ordinal);
        byTurn[NeedTurnNames.Done] = total - byStatus[NeedStatusNames.Draft];
        return new NeedFacets(
            byStatus, total, d[NeedTagNames.Available], d[NeedTagNames.Unavailable], d[NeedTagNames.Buying],
            d[NeedTagNames.Incomplete], d[NeedTagNames.AwaitingCompletion], completedThisMonth, byTurn);
    }
}

/// <summary>Inventory.Beneficiaries.View. <c>GET /api/needs/became-available</c>: Draft inventory needs tagged «متاح» - no
/// document yet and enough free stock across the family warehouses (D7) - in the board order (04). Its total is the badge.</summary>
internal sealed class GetNeedsBecameAvailableHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IProductDirectory products, INeedSupplyReader supply, INeedExpenseReader expenses)
    : IQueryHandler<GetNeedsBecameAvailableQuery, IReadOnlyList<NeedDto>>
{
    public async Task<Result<IReadOnlyList<NeedDto>>> HandleAsync(GetNeedsBecameAvailableQuery query, CancellationToken ct = default)
    {
        bool health = currentUser.HasHealth();
        IQueryable<Need> q = NeedView.Visible(db, db.Needs, health)
            .Where(n => n.Status == NeedStatus.Draft && (n.Kind == NeedKind.Issue || n.Kind == NeedKind.Lending));
        List<Need> rows = await q.AsNoTracking().ToListAsync(ct);
        Guid[] ids = [.. (await NeedView.ClassifyAsync(supply, rows, ct)).Available];
        return await NeedBoardQuery.PageAsync(
            new NeedView(db, products, supply, expenses), q.Where(n => ids.Contains(n.Id)), query.Page, query.PageSize, health,
            NeedView.CanSeeMoney(currentUser), NeedView.Caller(currentUser), ct);
    }
}
