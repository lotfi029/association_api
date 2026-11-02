using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features;

/// <summary>FC A3 (plan §4): the families list's needs filters. A root or category under a SENSITIVE root is a health
/// filter - without <c>Members.Health</c> the list answers empty, like an unknown id (FC-FIX-1, F4), checked by <see cref="IsSensitiveAsync"/>.</summary>
internal static class NeedFilters
{
    /// <summary>The seeded «زواج» root (fixed id, F9).</summary>
    public static readonly Guid MarriageRootId = Guid.Parse("0f1c0205-0000-7000-8000-000002000000");

    private static readonly NeedLineStatus[] OpenStatuses = [NeedLineStatus.Open, NeedLineStatus.Waiting, NeedLineStatus.InProgress];

    public static async Task<bool> IsSensitiveAsync(BeneficiariesDbContext db, GetFamiliesQuery query, CancellationToken ct)
    {
        Guid[] ids = [.. new[] { query.NeedRootId, query.NeedCategoryId }.OfType<Guid>()];
        if (ids.Length == 0)
        {
            return false;
        }

        List<NeedCategory> all = await db.NeedCategories.AsNoTracking().ToListAsync(ct);
        var byId = all.ToDictionary(c => c.Id);
        return ids.Any(id => byId.TryGetValue(id, out NeedCategory? c) && NeedTree.RootOf(byId, c).IsSensitive);
    }

    public static IQueryable<Family> Apply(BeneficiariesDbContext db, IQueryable<Family> families, GetFamiliesQuery query, bool health)
    {
        IQueryable<Need> visible = health ? db.Needs : db.Needs.Where(n => !SensitiveNeeds.NeedIds(db).Contains(n.Id));
        if (query.NeedRootId is Guid root)
        {
            families = families.Where(f => visible.Any(n => n.FamilyId == f.Id && n.CategoryId == root && n.Status != NeedLineStatus.Cancelled));
        }

        if (query.NeedCategoryId is Guid category)
        {
            families = families.Where(f => visible.Any(n => n.FamilyId == f.Id && n.Status != NeedLineStatus.Cancelled
                && (n.CategoryId == category || db.NeedLines.Any(l => l.NeedId == n.Id && l.CategoryId == category))));
        }

        if (query.HasOpenNeeds is bool open)
        {
            families = families.Where(f => f.OpenNeedsCount > 0 == open);
        }

        if (query.HasWaitingLines is bool waiting)
        {
            families = families.Where(f => f.WaitingLinesCount > 0 == waiting);
        }

        if (query.HasOpenMarriageNeed is bool marriage)
        {
            families = families.Where(f => db.Needs.Any(n => n.FamilyId == f.Id && n.CategoryId == MarriageRootId && OpenStatuses.Contains(n.Status)) == marriage);
        }

        return families;
    }
}

/// <summary>FC A3 (H1): tree helpers - a node's root (rules live there) and whether a node lies under a root.</summary>
internal static class NeedTree
{
    public static NeedCategory RootOf(IReadOnlyDictionary<Guid, NeedCategory> byId, NeedCategory node)
    {
        NeedCategory current = node;
        for (int i = 0; i < NeedCategory.MaxLevel && current.ParentId is Guid p && byId.TryGetValue(p, out NeedCategory? parent); i++)
        {
            current = parent;
        }

        return current;
    }
}
