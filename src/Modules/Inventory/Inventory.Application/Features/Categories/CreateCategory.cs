using BuildingBlocks.Messaging;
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
    public CreateCategoryValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NameEn).MaximumLength(150);
    }
}

/// <summary>Inventory.Categories.Create. FR-CAT-001: one level of nesting - a category whose
/// own parent is non-null cannot itself be chosen as a parent.</summary>
internal sealed class CreateCategoryHandler(InventoryDbContext db) : ICommandHandler<CreateCategoryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateCategoryCommand command, CancellationToken ct = default)
    {
        if (command.ParentCategoryId is { } parentId)
        {
            ProductCategory? parent = await db.ProductCategories.FirstOrDefaultAsync(c => c.Id == parentId, ct);
            if (parent is null)
            {
                return Result.Failure<Guid>(ProductCategoryErrors.ParentNotFound);
            }

            if (parent.ParentCategoryId is not null)
            {
                return Result.Failure<Guid>(ProductCategoryErrors.ParentMustBeTopLevel);
            }
        }

        var category = ProductCategory.Create(command.NameAr, command.NameEn, command.ParentCategoryId);
        db.ProductCategories.Add(category);
        await db.SaveChangesAsync(ct);
        return Result.Success(category.Id);
    }
}
