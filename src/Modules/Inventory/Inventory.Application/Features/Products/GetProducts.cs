using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Application.Features.Categories;
using Inventory.Contracts.Products;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Products;

internal sealed class GetProductsHandler(InventoryDbContext db) : IQueryHandler<GetProductsQuery, IReadOnlyList<ProductSummary>>
{
    public async Task<Result<IReadOnlyList<ProductSummary>>> HandleAsync(GetProductsQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Products.Product> products = db.Products;
        if (!query.IncludeInactive)
        {
            products = products.Where(p => p.IsActive);
        }

        // CAT: a category filter takes its sub-categories with it unless the caller turns that off.
        if (await CategoryTree.FilterIdsAsync(db, query.CategoryId, query.IncludeSubcategories, ct) is { } categoryIds)
        {
            products = products.Where(p => categoryIds.Contains(p.CategoryId));
        }

        PagedList<ProductSummary> summaries = await products
            .OrderBy(p => p.Sku).ThenBy(p => p.Id)
            .Select(p => new ProductSummary(
                p.Id, p.Sku, p.NameAr, p.CategoryId, p.UnitOfMeasureId,
                p.IsBatchTracked, p.ShelfLifeDays, p.Description, p.IsActive, p.IsLendable, p.DefaultLoanDays))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<ProductSummary>>(summaries);
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetProductsPagingValidator : AbstractValidator<GetProductsQuery>
{
    public GetProductsPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
