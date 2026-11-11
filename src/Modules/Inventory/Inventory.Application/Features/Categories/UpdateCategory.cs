using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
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
        // CAT: one lock for every tree edit, taken before the category is read.
        await AdvisoryLock.AcquireXactAsync(db, [CategoryTree.LockKey], ct);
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

            // The parent's rules apply only when the parent changes: a rename never fails on them.
            if (category.ParentCategoryId != parentId)
            {
                CategoryTree tree = await CategoryTree.LoadAsync(db, ct);
                if (!tree.Contains(parentId))
                {
                    return Result.Failure(ProductCategoryErrors.ParentNotFound);
                }

                if (tree.IsInSubtree(parentId, command.Id))
                {
                    return Result.Failure(ProductCategoryErrors.Cycle);
                }

                if (category.IsActive && !tree.IsActive(parentId))
                {
                    return Result.Failure(ProductCategoryErrors.ParentInactive);
                }

                if (tree.LevelOf(parentId) + tree.HeightOf(command.Id) > ProductCategory.MaxDepth)
                {
                    return Result.Failure(ProductCategoryErrors.TooDeep);
                }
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
