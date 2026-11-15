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

internal sealed class CreateCategoryValidator : AbstractValidator<CreateItemGroupCommand>
{
    public CreateCategoryValidator() => RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
}

/// <summary>Inventory.Categories.Create. CAT: a tree up to <see cref="ItemGroup.MaxDepth"/> levels;
/// the parent must be active.</summary>
internal sealed class CreateCategoryHandler(InventoryDbContext db) : ICommandHandler<CreateItemGroupCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateItemGroupCommand command, CancellationToken ct = default)
    {
        if (command.ParentId is { } parentId)
        {
            // One lock for every tree edit, then the tree is read: a concurrent move can't change the depth.
            await AdvisoryLock.AcquireXactAsync(db, [CategoryTree.LockKey], ct);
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
        await db.SaveChangesAsync(ct);
        return Result.Success(category.Id);
    }
}
