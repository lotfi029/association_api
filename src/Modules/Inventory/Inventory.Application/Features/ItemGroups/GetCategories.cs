using BuildingBlocks.Messaging;
using Inventory.Contracts.ItemGroups;
using Inventory.Domain.Items;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Categories;

internal sealed class GetCategoriesHandler(InventoryDbContext db) : IQueryHandler<GetItemGroupsQuery, IReadOnlyList<ItemGroupSummary>>
{
    public async Task<Result<IReadOnlyList<ItemGroupSummary>>> HandleAsync(GetItemGroupsQuery query, CancellationToken ct = default)
    {
        // CAT: the whole tree is read once (a small table); level and path come from it.
        CategoryTree tree = await CategoryTree.LoadAsync(db, ct);
        IQueryable<Domain.Items.ItemGroup> categories = db.ItemGroups.AsNoTracking();
        if (!query.IncludeInactive)
        {
            categories = categories.Where(c => c.IsActive);
        }

        var rows = await categories.Select(c => new { c.Id, c.NameAr, c.ParentId, c.IsActive, c.Code, c.SortOrder }).ToListAsync(ct);
        // J (D-7): tree order - each parent's children by their display order, depth first.
        ILookup<Guid?, ItemGroupSummary> byParent = rows
            .Select(c => new ItemGroupSummary(c.Id, c.NameAr, c.ParentId, c.IsActive, tree.LevelOf(c.Id), tree.PathOf(c.Id), c.Code, c.SortOrder))
            .ToLookup(c => c.ParentId);
        HashSet<Guid> present = [.. rows.Select(r => r.Id)];
        List<ItemGroupSummary> summaries = [];
        void Walk(Guid? parent)
        {
            foreach (ItemGroupSummary child in byParent[parent].OrderBy(c => c.SortOrder).ThenBy(c => c.NameAr, StringComparer.Ordinal).ThenBy(c => c.Id))
            {
                summaries.Add(child);
                Walk(child.Id);
            }
        }

        Walk(null);

        // A row whose parent is filtered out (inactive) still comes back, after the tree.
        summaries.AddRange(rows.Where(r => r.ParentId is { } p && !present.Contains(p))
            .Select(c => byParent[c.ParentId].First(x => x.Id == c.Id)).OrderBy(c => c.PathAr, StringComparer.Ordinal));

        return Result.Success<IReadOnlyList<ItemGroupSummary>>(summaries);
    }
}
