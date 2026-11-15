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

        var rows = await categories.Select(c => new { c.Id, c.NameAr, c.ParentId, c.IsActive, c.Code }).ToListAsync(ct);
        List<ItemGroupSummary> summaries = [.. rows
            .Select(c => new ItemGroupSummary(c.Id, c.NameAr, c.ParentId, c.IsActive, tree.LevelOf(c.Id), tree.PathOf(c.Id), c.Code))
            .OrderBy(c => c.PathAr, StringComparer.Ordinal).ThenBy(c => c.Id)];

        return Result.Success<IReadOnlyList<ItemGroupSummary>>(summaries);
    }
}
