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
        RuleFor(c => c.NameEn).MaximumLength(150);
        RuleFor(c => c.CategoryId).NotEmpty();
        RuleFor(c => c.UnitOfMeasureId).NotEmpty();
        RuleFor(c => c.Description).MaximumLength(500);
    }
}

/// <summary>Inventory.Products.Update. <c>IsBatchTracked</c> is not updatable here - immutable
/// once created (N1's own entity doc comment); nothing yet reads/writes stock transactions to
/// enforce the stronger "immutable once any stock transaction exists" rule literally, since N4
/// hasn't shipped the stock engine yet. The unit of measure is left updatable for the same
/// reason - N4 is where the immutability check belongs, against a real
/// <c>StockTransactions</c> read, not guessed at here ahead of it.</summary>
internal sealed class UpdateProductHandler(InventoryDbContext db) : ICommandHandler<UpdateProductCommand>
{
    public async Task<Result> HandleAsync(UpdateProductCommand command, CancellationToken ct = default)
    {
        Product? product = await db.Products.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (product is null)
        {
            return Result.Failure(ProductErrors.NotFound);
        }

        if (!await db.ProductCategories.AnyAsync(c => c.Id == command.CategoryId, ct))
        {
            return Result.Failure(ProductErrors.CategoryNotFound);
        }

        if (!await db.UnitsOfMeasure.AnyAsync(u => u.Id == command.UnitOfMeasureId, ct))
        {
            return Result.Failure(ProductErrors.UnitOfMeasureNotFound);
        }

        product.Update(command.NameAr, command.NameEn, command.CategoryId, command.UnitOfMeasureId, command.ShelfLifeDays, command.Description);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
