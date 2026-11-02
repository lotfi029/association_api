using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts.Products;
using Inventory.Domain.Errors;
using Inventory.Domain.Products;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Products;

internal sealed class SetMinimumStockLevelValidator : AbstractValidator<SetMinimumStockLevelCommand>
{
    public SetMinimumStockLevelValidator()
    {
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.MinimumQuantity).GreaterThanOrEqualTo(0);
    }
}

/// <summary>Inventory.Products.SetStockLevel. Upserts - a product/warehouse pair with no row yet
/// gets one created; an existing pair is updated in place (N9's <c>LowStockJob</c> reads this
/// table, not a per-warehouse default).</summary>
internal sealed class SetMinimumStockLevelHandler(InventoryDbContext db) : ICommandHandler<SetMinimumStockLevelCommand>
{
    public async Task<Result> HandleAsync(SetMinimumStockLevelCommand command, CancellationToken ct = default)
    {
        if (!await db.Products.AnyAsync(p => p.Id == command.ProductId, ct))
        {
            return Result.Failure(ProductErrors.NotFound);
        }

        if (!await db.Warehouses.AnyAsync(w => w.Id == command.WarehouseId, ct))
        {
            return Result.Failure(Domain.Errors.WarehouseErrors.NotFound);
        }

        ProductStockLevel? level = await db.ProductStockLevels
            .FirstOrDefaultAsync(l => l.ProductId == command.ProductId && l.WarehouseId == command.WarehouseId, ct);

        if (level is null)
        {
            Result<ProductStockLevel> levelResult = ProductStockLevel.Create(command.ProductId, command.WarehouseId, command.MinimumQuantity).AddTo(db.ProductStockLevels);
            if (levelResult.IsFailure)
            {
                return levelResult.Error;
            }
        }
        else
        {
            Result setMinimumQuantityResult = level.SetMinimumQuantity(command.MinimumQuantity);
            if (setMinimumQuantityResult.IsFailure)
            {
                return setMinimumQuantityResult.Error;
            }

        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
