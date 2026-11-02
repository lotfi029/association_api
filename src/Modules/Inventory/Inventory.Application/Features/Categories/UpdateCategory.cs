using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Categories;
using Inventory.Domain.Errors;
using Inventory.Domain.Lookups;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Categories;

internal sealed class UpdateCategoryValidator : AbstractValidator<UpdateCategoryCommand>
{
    public UpdateCategoryValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
    }
}

internal sealed class UpdateCategoryHandler(InventoryDbContext db) : ICommandHandler<UpdateCategoryCommand>
{
    public async Task<Result> HandleAsync(UpdateCategoryCommand command, CancellationToken ct = default)
    {
        ProductCategory? category = await db.ProductCategories.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null)
        {
            return Result.Failure(ProductCategoryErrors.NotFound);
        }

        if (command.ParentCategoryId is { } parentId)
        {
            if (parentId == command.Id)
            {
                return Result.Failure(ProductCategoryErrors.CannotBeOwnParent);
            }

            ProductCategory? parent = await db.ProductCategories.FirstOrDefaultAsync(c => c.Id == parentId, ct);
            if (parent is null)
            {
                return Result.Failure(ProductCategoryErrors.ParentNotFound);
            }

            if (parent.ParentCategoryId is not null)
            {
                return Result.Failure(ProductCategoryErrors.ParentMustBeTopLevel);
            }
        }

        Result updateResult = category.Update(command.NameAr, command.ParentCategoryId);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
