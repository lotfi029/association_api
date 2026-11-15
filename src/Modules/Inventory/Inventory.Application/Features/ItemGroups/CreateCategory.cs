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

internal sealed class CreateCategoryValidator : AbstractValidator<CreateItemGroupCommand>
{
    public CreateCategoryValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.SortOrder).InclusiveBetween(1, 100_000).When(c => c.SortOrder is not null);
    }
}

/// <summary>Inventory.Categories.Create. CAT: a tree up to <see cref="ItemGroup.MaxDepth"/> levels;
/// the parent must be active.</summary>
internal sealed class CreateCategoryHandler(InventoryDbContext db) : ICommandHandler<CreateItemGroupCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateItemGroupCommand command, CancellationToken ct = default)
    {
        // One lock for every tree edit (J: and every order write), then the tree is read: a concurrent move can't change the depth.
        await AdvisoryLock.AcquireXactAsync(db, [CategoryTree.LockKey], ct);
        if (command.ParentId is { } parentId)
        {
            CategoryTree tree = await CategoryTree.LoadAsync(db, ct);
            if (!tree.Contains(parentId))
            {
                return Result.Failure<Guid>(ItemGroupErrors.ParentNotFound);
            }

            if (!tree.IsActive(parentId))
            {
                return Result.Failure<Guid>(ItemGroupErrors.ParentInactive);
            }

            if (tree.LevelOf(parentId) + 1 > ItemGroup.MaxDepth)
            {
                return Result.Failure<Guid>(ItemGroupErrors.TooDeep);
            }
        }

        Result<ItemGroup> categoryResult = ItemGroup.Create(await LookupCodes.ItemGroupAsync(db, ct), command.NameAr, command.ParentId).AddTo(db.ItemGroups);
        if (categoryResult.IsFailure)
        {
            return categoryResult.Error;
        }

        ItemGroup category = categoryResult.Value!;
        IQueryable<ItemGroup> siblings = db.ItemGroups.Where(g => g.ParentId == command.ParentId);
        if (command.SortOrder is { } requested)
        {
            if (await siblings.Where(g => g.SortOrder == requested).Select(g => g.NameAr).FirstOrDefaultAsync(ct) is { } holder)
            {
                return LookupErrors.SortOrderTaken(requested, holder);
            }

            category.SetSortOrder(requested);
        }
        else
        {
            category.SetSortOrder(await LookupOrder.NextAsync(siblings.Select(g => g.SortOrder), ct));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(category.Id);
    }
}
