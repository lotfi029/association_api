using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts.ItemGroups;
using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Inventory.Domain.Lookups;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Categories;

internal sealed class UpdateCategoryValidator : AbstractValidator<UpdateItemGroupCommand>
{
    public UpdateCategoryValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
    }
}

internal sealed class UpdateCategoryHandler(InventoryDbContext db) : ICommandHandler<UpdateItemGroupCommand>
{
    public async Task<Result> HandleAsync(UpdateItemGroupCommand command, CancellationToken ct = default)
    {
        // CAT: one lock for every tree edit, taken before the category is read.
        await AdvisoryLock.AcquireXactAsync(db, [CategoryTree.LockKey], ct);
        ItemGroup? category = await db.ItemGroups.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null)
        {
            return Result.Failure(ItemGroupErrors.NotFound);
        }

        if (command.ParentId is { } parentId)
        {
            if (parentId == command.Id)
            {
                return Result.Failure(ItemGroupErrors.CannotBeOwnParent);
            }

            // The parent's rules apply only when the parent changes: a rename never fails on them.
            if (category.ParentId != parentId)
            {
                CategoryTree tree = await CategoryTree.LoadAsync(db, ct);
                if (!tree.Contains(parentId))
                {
                    return Result.Failure(ItemGroupErrors.ParentNotFound);
                }

                if (tree.IsInSubtree(parentId, command.Id))
                {
                    return Result.Failure(ItemGroupErrors.Cycle);
                }

                if (category.IsActive && !tree.IsActive(parentId))
                {
                    return Result.Failure(ItemGroupErrors.ParentInactive);
                }

                if (tree.LevelOf(parentId) + tree.HeightOf(command.Id) > ItemGroup.MaxDepth)
                {
                    return Result.Failure(ItemGroupErrors.TooDeep);
                }
            }
        }

        Result updateResult = category.Update(command.NameAr, command.ParentId);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
