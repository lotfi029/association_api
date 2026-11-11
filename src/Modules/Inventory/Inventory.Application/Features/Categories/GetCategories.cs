using BuildingBlocks.Messaging;
using Inventory.Contracts.Categories;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Categories;

internal sealed class GetCategoriesHandler(InventoryDbContext db) : IQueryHandler<GetCategoriesQuery, IReadOnlyList<CategorySummary>>
{
    public async Task<Result<IReadOnlyList<CategorySummary>>> HandleAsync(GetCategoriesQuery query, CancellationToken ct = default)
    {
        // CAT: the whole tree is read once (a small table); level and path come from it.
        CategoryTree tree = await CategoryTree.LoadAsync(db, ct);
        IQueryable<Domain.Lookups.ProductCategory> categories = db.ProductCategories.AsNoTracking();
        if (!query.IncludeInactive)
        {
            categories = categories.Where(c => c.IsActive);
        }

        var rows = await categories.Select(c => new { c.Id, c.NameAr, c.ParentCategoryId, c.IsActive }).ToListAsync(ct);
        List<CategorySummary> summaries = [.. rows
            .Select(c => new CategorySummary(c.Id, c.NameAr, c.ParentCategoryId, c.IsActive, tree.LevelOf(c.Id), tree.PathOf(c.Id)))
            .OrderBy(c => c.PathAr, StringComparer.Ordinal).ThenBy(c => c.Id)];

        return Result.Success<IReadOnlyList<CategorySummary>>(summaries);
    }
}
