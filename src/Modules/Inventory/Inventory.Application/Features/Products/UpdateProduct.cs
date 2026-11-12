using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Products;
using Inventory.Domain.Errors;
using Inventory.Domain.Products;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Products;

internal sealed class UpdateProductValidator : AbstractValidator<UpdateProductCommand>
{
    public UpdateProductValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.CategoryId).NotEmpty();
        RuleFor(c => c.UnitOfMeasureId).NotEqual(Guid.Empty).When(c => c.UnitOfMeasureId is not null);
        RuleFor(c => c.Description).MaximumLength(500);
    }
}

/// <summary>Inventory.Products.Update. <c>IsBatchTracked</c> is not updatable here - immutable
/// once created (N1's own entity doc comment); nothing yet reads/writes stock transactions to
/// enforce the stronger "immutable once any stock transaction exists" rule literally, since N4
/// hasn't shipped the stock engine yet. RV3 (INV-F2): the unit of measure is fixed once stock
/// has moved for the product (409 <c>Product.UnitLocked</c>).</summary>
internal sealed class UpdateProductHandler(InventoryDbContext db) : ICommandHandler<UpdateProductCommand>
{
    public async Task<Result> HandleAsync(UpdateProductCommand command, CancellationToken ct = default)
    {
        Product? product = await db.Products.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (product is null)
        {
            return Result.Failure(ProductErrors.NotFound);
        }

        // RVF: a NEW category or unit must be active; the item's current one may stay even if it was deactivated since.
        if (!await db.ProductCategories.AnyAsync(c => c.Id == command.CategoryId && (c.IsActive || c.Id == product.CategoryId), ct))
        {
            return Result.Failure(ProductErrors.CategoryNotFound);
        }

        if (command.UnitOfMeasureId is { } unitId && !await db.UnitsOfMeasure.AnyAsync(u => u.Id == unitId && (u.IsActive || u.Id == product.UnitOfMeasureId), ct))
        {
            return Result.Failure(ProductErrors.UnitOfMeasureNotFound);
        }

        // RV3 (INV-F2, deferred from N3 to N4 and never done): once stock has moved for the product (it has a
        // batch), its unit is fixed - changing it would silently re-denominate every ledger row, need and
        // report (500 kg would read as 500 cartons). ProductBatches, not StockTransactions: same fact, and
        // not a warehouse-scoped set (this is an org-wide master-data check).
        // UOM: a balance's unit is its batch's, so a set default unit is what the Kitchen and purchase orders were written in -
        // it stays fixed once stock has moved; an item with no default may take one at any time.
        if (product.UnitOfMeasureId is not null && command.UnitOfMeasureId != product.UnitOfMeasureId
            && await db.ProductBatches.AnyAsync(b => b.ProductId == product.Id, ct))
        {
            return Result.Failure(ProductErrors.UnitLocked);
        }

        Result updateResult = product.Update(command.NameAr, command.CategoryId, command.UnitOfMeasureId, command.ShelfLifeDays, command.Description);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
