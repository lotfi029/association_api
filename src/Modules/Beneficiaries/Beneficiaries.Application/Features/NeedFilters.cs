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
    public static readonly Guid MarriageRootId = NeedRoots.Marriage;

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
        IQueryable<Need> visible = health ? db.Needs : db.Needs.Where(n => !SensitiveNeeds.CategoryIds(db).Contains(n.CategoryId));
        if (query.NeedRootId is Guid root)
        {
            // NWF: a need's category is the picked node, so "under this root" is the root itself or one of its descendants.
            IQueryable<Guid> branch = Branch(db, root);
            families = families.Where(f => visible.Any(n => n.FamilyId == f.Id && branch.Contains(n.CategoryId) && n.Status != NeedStatus.Cancelled));
        }

        if (query.NeedCategoryId is Guid category)
        {
            families = families.Where(f => visible.Any(n => n.FamilyId == f.Id && n.CategoryId == category && n.Status != NeedStatus.Cancelled));
        }

        // RD2 (M4): without Members.Health «بها احتياجات مفتوحة» leaves out sensitive needs (the facet counts use the same
        // predicate); with it, the stored count answers. NWF: «بها بنود انتظار» went with the need lines.
        if (query.HasOpenNeeds is bool open)
        {
            families = open
                ? families.Where(FamilyFilters.NeedsPredicate(db, health, true))
                : families.Where(FamilyFilters.Not(FamilyFilters.NeedsPredicate(db, health, true)));
        }

        if (query.HasOpenMarriageNeed is bool marriage)
        {
            IQueryable<Guid> branch = Branch(db, MarriageRootId);
            families = families.Where(f => db.Needs.Any(n => n.FamilyId == f.Id && branch.Contains(n.CategoryId) && n.Status == NeedStatus.Draft) == marriage);
        }

        return families;
    }

    /// <summary>A root and its descendants (<see cref="NeedCategory.MaxLevel"/> = 3).</summary>
    private static IQueryable<Guid> Branch(BeneficiariesDbContext db, Guid rootId)
    {
        IQueryable<Guid> level2 = db.NeedCategories.Where(c => c.ParentId == rootId).Select(c => c.Id);
        IQueryable<Guid> level3 = db.NeedCategories.Where(c => c.ParentId != null && level2.Contains(c.ParentId.Value)).Select(c => c.Id);
        return db.NeedCategories.Where(c => c.Id == rootId).Select(c => c.Id).Concat(level2).Concat(level3);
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
