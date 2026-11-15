using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts.Lookups;
using SharedKernel;

namespace Kitchen.Application.Features.Lookups;

internal sealed class GetProductLookupValidator : AbstractValidator<GetProductLookupQuery>
{
    public GetProductLookupValidator() =>
        RuleFor(q => q.Ids).Must(ids => ids is null || ids.Count <= 200).WithMessage("Ids must not contain more than 200 entries.");
}

/// <summary>Kitchen.Kitchens.View (G1) - lets a Cook, who holds no <c>Inventory.Products.*</c>
/// permission, resolve product names. Dual mode: <see cref="GetProductLookupQuery.Ids"/> non-empty
/// resolves those exact products through <see cref="IProductDirectory.GetAsync"/> - active AND
/// inactive, <see cref="ProductLookupItem.IsActive"/> set from the source, since an existing
/// recipe/request/stock row must still show a deactivated product's name. Otherwise falls back to
/// <see cref="IProductDirectory.SearchAsync"/> against active products only (still populating
/// <c>IsActive: true</c> on those rows for DTO consistency).</summary>
internal sealed class GetProductLookupHandler(IProductDirectory productDirectory)
    : IQueryHandler<GetProductLookupQuery, IReadOnlyList<ProductLookupItem>>
{
    public async Task<Result<IReadOnlyList<ProductLookupItem>>> HandleAsync(GetProductLookupQuery query, CancellationToken ct = default)
    {
        if (query.Ids is { Count: > 0 })
        {
            IReadOnlyList<ProductRef> products = await productDirectory.GetAsync(query.Ids, ct);
            return Result.Success<IReadOnlyList<ProductLookupItem>>([.. products.Select(ToItem)]);
        }

        int take = Math.Clamp(query.Take <= 0 ? 20 : query.Take, 1, 50);
        IReadOnlyList<ProductRef> found = await productDirectory.SearchAsync(query.Search, take, activeOnly: true, ct);

        return Result.Success<IReadOnlyList<ProductLookupItem>>([.. found.Select(ToItem)]);
    }

    private static ProductLookupItem ToItem(ProductRef p) =>
        new(p.Id, p.Sku, p.NameAr, p.UnitNameAr, p.AllowsFractions, p.IsActive, p.StockUomId ?? p.UnitOfMeasureId, p.IsTemplate);
}
