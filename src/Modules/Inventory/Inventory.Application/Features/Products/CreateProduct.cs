using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Products;
using Inventory.Domain.Errors;
using Inventory.Domain.Products;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Products;

internal sealed class CreateProductValidator : AbstractValidator<CreateProductCommand>
{
    public CreateProductValidator()
    {
        RuleFor(c => c.Sku).MaximumLength(50);
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.CategoryId).NotEmpty();
        RuleFor(c => c.UnitOfMeasureId).NotEqual(Guid.Empty).When(c => c.UnitOfMeasureId is not null);
        RuleFor(c => c.Description).MaximumLength(500);
    }
}

/// <summary>Inventory.Products.Create.</summary>
internal sealed class CreateProductHandler(InventoryDbContext db) : ICommandHandler<CreateProductCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateProductCommand command, CancellationToken ct = default)
    {
        if (!await db.ProductCategories.AnyAsync(c => c.Id == command.CategoryId && c.IsActive, ct)) // RVF: an active category
        {
            return Result.Failure<Guid>(ProductErrors.CategoryNotFound);
        }

        // UOM: the default unit is optional - an item with none takes it from its first receipt line.
        if (command.UnitOfMeasureId is { } unitId && !await db.UnitsOfMeasure.AnyAsync(u => u.Id == unitId && u.IsActive, ct)) // RVF: an active unit
        {
            return Result.Failure<Guid>(ProductErrors.UnitOfMeasureNotFound);
        }

        string sku = string.IsNullOrWhiteSpace(command.Sku)
            ? await DocumentNumbering.NextAsync(db, "sku_number_seq", "SKU", 5, ct)
            : command.Sku;

        if (await db.Products.AnyAsync(p => p.Sku == sku, ct))
        {
            return Result.Failure<Guid>(ProductErrors.SkuTaken);
        }

        Result<Product> productResult = Product.Create(
            sku, command.NameAr, command.CategoryId, command.UnitOfMeasureId,
            command.IsBatchTracked, command.ShelfLifeDays, command.Description);
        if (productResult.IsFailure)
        {
            return productResult.Error;
        }

        Product product = productResult.Value!;

        db.Products.Add(product);
        await db.SaveChangesAsync(ct);
        return Result.Success(product.Id);
    }
}
