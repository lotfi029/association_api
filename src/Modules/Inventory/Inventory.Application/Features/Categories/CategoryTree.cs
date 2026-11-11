using Inventory.Domain.Lookups;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Application.Features.Categories;

/// <summary>CAT: the one place for category tree arithmetic. Categories are a small master-data
/// table, so the whole (id, parent, name, active) set is read once and walked in memory - never a
/// recursive query per level.</summary>
internal sealed class CategoryTree
{
    /// <summary>Tag "CT" - one key for every tree edit, so two concurrent moves can't build a cycle.</summary>
    public const long LockKey = 0x4354_0000_0000_0001;

    private readonly Dictionary<Guid, Node> nodes;
    private readonly ILookup<Guid?, Node> children;

    private CategoryTree(List<Node> rows)
    {
        nodes = rows.ToDictionary(n => n.Id);
        children = rows.ToLookup(n => n.ParentId);
    }

    public static async Task<CategoryTree> LoadAsync(InventoryDbContext db, CancellationToken ct)
    {
        List<Node> rows = await db.ProductCategories.AsNoTracking()
            .Select(c => new Node(c.Id, c.ParentCategoryId, c.NameAr, c.IsActive))
            .ToListAsync(ct);
        return new CategoryTree(rows);
    }

    /// <summary>The ids a category filter matches: the category alone, or with its whole subtree.
    /// Null when there is no filter.</summary>
    public static async Task<IReadOnlyList<Guid>?> FilterIdsAsync(
        InventoryDbContext db, Guid? categoryId, bool includeSubcategories, CancellationToken ct)
    {
        if (categoryId is not { } id)
        {
            return null;
        }

        return includeSubcategories ? (await LoadAsync(db, ct)).SubtreeIds(id) : [id];
    }

    public bool Contains(Guid id) => nodes.ContainsKey(id);

    /// <summary>1 for a top-level category. A stored loop (never written by this code) stops at <see cref="ProductCategory.MaxDepth"/> + 1.</summary>
    public int LevelOf(Guid id)
    {
        int level = 1;
        Guid current = id;
        while (nodes.TryGetValue(current, out Node? node) && node.ParentId is { } parent && level <= ProductCategory.MaxDepth)
        {
            level++;
            current = parent;
        }

        return level;
    }

    /// <summary>1 for a category with no children.</summary>
    public int HeightOf(Guid id) => Height(id, 1);

    /// <summary>The category and every category under it.</summary>
    public IReadOnlyList<Guid> SubtreeIds(Guid id)
    {
        List<Guid> ids = [id];
        HashSet<Guid> seen = [id];
        for (int i = 0; i < ids.Count; i++)
        {
            foreach (Node child in children[ids[i]])
            {
                if (seen.Add(child.Id))
                {
                    ids.Add(child.Id);
                }
            }
        }

        return ids;
    }

    public bool IsInSubtree(Guid id, Guid subtreeRoot) => SubtreeIds(subtreeRoot).Contains(id);

    public bool HasActiveChildren(Guid id) => children[id].Any(c => c.IsActive);

    public bool IsActive(Guid id) => nodes.TryGetValue(id, out Node? node) && node.IsActive;

    /// <summary>«أغذية / حبوب / أرز».</summary>
    public string PathOf(Guid id)
    {
        List<string> names = [];
        Guid? current = id;
        while (current is { } c && nodes.TryGetValue(c, out Node? node) && names.Count <= ProductCategory.MaxDepth)
        {
            names.Add(node.NameAr);
            current = node.ParentId;
        }

        names.Reverse();
        return string.Join(" / ", names);
    }

    private int Height(Guid id, int depth)
    {
        if (depth > ProductCategory.MaxDepth)
        {
            return 1;
        }

        int below = 0;
        foreach (Node child in children[id])
        {
            below = Math.Max(below, Height(child.Id, depth + 1));
        }

        return 1 + below;
    }

    private sealed record Node(Guid Id, Guid? ParentId, string NameAr, bool IsActive);
}
