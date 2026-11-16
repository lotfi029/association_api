using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Application.Features.Ordering;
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
        RuleFor(c => c.SortOrder).InclusiveBetween(1, 100_000).When(c => c.SortOrder is not null);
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

        // J (D-7): the order is unique among the parent's children. A move to another parent takes max + 1 there unless an
        // order is given; the same parent keeps the order unless one is given.
        bool parentChanged = category.ParentId != command.ParentId;
        int? newOrder = command.SortOrder is { } given && given != category.SortOrder ? given : null;
        if (newOrder is { } requested)
        {
            if (await db.ItemGroups.Where(g => g.ParentId == command.ParentId && g.Id != command.Id && g.SortOrder == requested)
                    .Select(g => g.NameAr).FirstOrDefaultAsync(ct) is { } holder)
            {
                return LookupErrors.SortOrderTaken(requested, holder);
            }
        }
        else if (parentChanged)
        {
            newOrder = await LookupOrder.NextAsync(db.ItemGroups.Where(g => g.ParentId == command.ParentId).Select(g => g.SortOrder), ct);
        }

        Result updateResult = category.Update(command.NameAr, command.ParentId);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        if (newOrder is { } order)
        {
            category.SetSortOrder(order);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
