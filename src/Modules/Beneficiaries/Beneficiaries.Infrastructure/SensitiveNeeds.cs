using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure;

/// <summary>F4 (RVF: moved here from Application so the endpoints use the same rule): a need is SENSITIVE when its
/// category's root is (medical). Without <c>Members.Health</c> it is absent from every read and an income or expense line
/// tied to one shows its type and amount only.</summary>
internal static class SensitiveNeeds
{
    /// <summary>NWF: a need's <c>CategoryId</c> is the node the user picked, not its root (03), and only a root carries
    /// <c>IsSensitive</c> - so the rule is "the node's root is sensitive": the roots, their children and grandchildren
    /// (<see cref="Domain.Needs.NeedCategory.MaxLevel"/> = 3).</summary>
    public static IQueryable<Guid> CategoryIds(BeneficiariesDbContext db)
    {
        IQueryable<Guid> roots = db.NeedCategories.Where(c => c.IsSensitive).Select(c => c.Id);
        IQueryable<Guid> level2 = db.NeedCategories.Where(c => c.ParentId != null && roots.Contains(c.ParentId.Value)).Select(c => c.Id);
        IQueryable<Guid> level3 = db.NeedCategories.Where(c => c.ParentId != null && level2.Contains(c.ParentId.Value)).Select(c => c.Id);
        return roots.Concat(level2).Concat(level3);
    }

    /// <summary>NWF: the pre-NWF rows that belonged to a sensitive need (<see cref="Domain.Needs.LegacySensitiveId"/>) - old
    /// audit rows and money lines whose link the migration removed. Fail closed: hidden without Members.Health.</summary>
    public static IQueryable<Guid> LegacyIds(BeneficiariesDbContext db) => db.LegacySensitiveIds.Select(l => l.Id);

    public static IQueryable<Guid> NeedIds(BeneficiariesDbContext db) =>
        db.Needs.Where(n => CategoryIds(db).Contains(n.CategoryId)).Select(n => n.Id);
}
