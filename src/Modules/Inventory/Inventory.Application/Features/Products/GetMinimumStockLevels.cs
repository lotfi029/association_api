using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Products;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Products;

internal sealed class GetMinimumStockLevelsValidator : AbstractValidator<GetMinimumStockLevelsQuery>
{
    public GetMinimumStockLevelsValidator() => RuleFor(q => q.ProductId).NotEmpty();
}

internal sealed class GetMinimumStockLevelsHandler(InventoryDbContext db)
    : IQueryHandler<GetMinimumStockLevelsQuery, IReadOnlyList<MinimumStockLevelItem>>
{
    public async Task<Result<IReadOnlyList<MinimumStockLevelItem>>> HandleAsync(GetMinimumStockLevelsQuery query, CancellationToken ct = default)
    {
        List<MinimumStockLevelItem> levels = await db.ProductStockLevels
            .Where(l => l.ProductId == query.ProductId)
            .Select(l => new MinimumStockLevelItem(l.ProductId, l.WarehouseId, l.MinimumQuantity))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<MinimumStockLevelItem>>(levels);
    }
}
