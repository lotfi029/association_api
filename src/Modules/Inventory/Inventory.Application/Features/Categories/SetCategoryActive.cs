using BuildingBlocks.Messaging;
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
        ProductCategory? category = await db.ProductCategories.FirstOrDefaultAsync(c => c.Id == command.Id, ct);
        if (category is null)
        {
            return Result.Failure(ProductCategoryErrors.NotFound);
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
