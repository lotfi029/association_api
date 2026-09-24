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
        IQueryable<Domain.Lookups.ProductCategory> categories = db.ProductCategories;
        if (!query.IncludeInactive)
        {
            categories = categories.Where(c => c.IsActive);
        }

        List<CategorySummary> summaries = await categories
            .OrderBy(c => c.NameAr).ThenBy(c => c.Id)
            .Select(c => new CategorySummary(c.Id, c.NameAr, c.NameEn, c.ParentCategoryId, c.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<CategorySummary>>(summaries);
    }
}
