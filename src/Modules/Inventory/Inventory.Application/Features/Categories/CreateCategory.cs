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

internal sealed class CreateCategoryValidator : AbstractValidator<CreateCategoryCommand>
{
    public CreateCategoryValidator() => RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
}

/// <summary>Inventory.Categories.Create. CAT: a tree up to <see cref="ProductCategory.MaxDepth"/> levels;
/// the parent must be active.</summary>
internal sealed class CreateCategoryHandler(InventoryDbContext db) : ICommandHandler<CreateCategoryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateCategoryCommand command, CancellationToken ct = default)
    {
        if (command.ParentCategoryId is { } parentId)
        {
            // One lock for every tree edit, then the tree is read: a concurrent move can't change the depth.
            await AdvisoryLock.AcquireXactAsync(db, [CategoryTree.LockKey], ct);
            CategoryTree tree = await CategoryTree.LoadAsync(db, ct);
            if (!tree.Contains(parentId))
            {
                return Result.Failure<Guid>(ProductCategoryErrors.ParentNotFound);
            }

            if (!tree.IsActive(parentId))
            {
                return Result.Failure<Guid>(ProductCategoryErrors.ParentInactive);
            }

            if (tree.LevelOf(parentId) + 1 > ProductCategory.MaxDepth)
            {
                return Result.Failure<Guid>(ProductCategoryErrors.TooDeep);
            }
        }

        Result<ProductCategory> categoryResult = ProductCategory.Create(command.NameAr, command.ParentCategoryId).AddTo(db.ProductCategories);
        if (categoryResult.IsFailure)
        {
            return categoryResult.Error;
        }

        ProductCategory category = categoryResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(category.Id);
    }
}
