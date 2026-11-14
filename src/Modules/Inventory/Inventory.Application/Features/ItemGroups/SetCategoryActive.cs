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

internal sealed class SetCategoryActiveValidator : AbstractValidator<SetItemGroupActiveCommand>
{
    public SetCategoryActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

internal sealed class SetCategoryActiveHandler(InventoryDbContext db) : ICommandHandler<SetItemGroupActiveCommand>
{
    public async Task<Result> HandleAsync(SetItemGroupActiveCommand command, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireXactAsync(db, [CategoryTree.LockKey], ct);
        ItemGroup? category = await db.ItemGroups.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null)
        {
            return Result.Failure(ItemGroupErrors.NotFound);
        }

        // CAT: an active category never sits under an inactive one.
        if (command.IsActive != category.IsActive)
        {
            CategoryTree tree = await CategoryTree.LoadAsync(db, ct);
            if (command.IsActive && category.ParentId is { } parentId && !tree.IsActive(parentId))
            {
                return Result.Failure(ItemGroupErrors.ParentInactive);
            }

            if (!command.IsActive && tree.HasActiveChildren(category.Id))
            {
                return Result.Failure(ItemGroupErrors.HasActiveChildren);
            }
        }

        if (command.IsActive)
        {
            category.Activate();
        }
        else
        {
            category.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
