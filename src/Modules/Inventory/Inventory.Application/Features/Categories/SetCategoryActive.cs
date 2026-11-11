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

internal sealed class SetCategoryActiveValidator : AbstractValidator<SetCategoryActiveCommand>
{
    public SetCategoryActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

internal sealed class SetCategoryActiveHandler(InventoryDbContext db) : ICommandHandler<SetCategoryActiveCommand>
{
    public async Task<Result> HandleAsync(SetCategoryActiveCommand command, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireXactAsync(db, [CategoryTree.LockKey], ct);
        ProductCategory? category = await db.ProductCategories.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null)
        {
            return Result.Failure(ProductCategoryErrors.NotFound);
        }

        // CAT: an active category never sits under an inactive one.
        if (command.IsActive != category.IsActive)
        {
            CategoryTree tree = await CategoryTree.LoadAsync(db, ct);
            if (command.IsActive && category.ParentCategoryId is { } parentId && !tree.IsActive(parentId))
            {
                return Result.Failure(ProductCategoryErrors.ParentInactive);
            }

            if (!command.IsActive && tree.HasActiveChildren(category.Id))
            {
                return Result.Failure(ProductCategoryErrors.HasActiveChildren);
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
