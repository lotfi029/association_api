using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts.Meals;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Meals;

internal sealed class UpdateRecipeIngredientValidator : AbstractValidator<UpdateRecipeIngredientCommand>
{
    public UpdateRecipeIngredientValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        // RV4 (KIT-L3): numeric(18,3) - 0.0004 passed GreaterThan(0), was stored as 0.000 and 500'd at confirm.
        RuleFor(c => c.QuantityPerYield).GreaterThan(0).PrecisionScale(18, 3, true).LessThanOrEqualTo(1_000_000_000m)
            .WithMessage("الكمية يجب أن تكون أكبر من صفر، بثلاث خانات عشرية على الأكثر، ولا تتجاوز مليار.");
    }
}

/// <summary>Kitchen.Meals.Update. Re-checks the product's own unit-fraction rule against the new
/// quantity - the product itself cannot have changed (an ingredient row never repoints to a
/// different product), but the quantity can.</summary>
internal sealed class UpdateRecipeIngredientQuantityHandler(
    KitchenDbContext db, IProductDirectory productDirectory)
    : ICommandHandler<UpdateRecipeIngredientCommand>
{
    public async Task<Result> HandleAsync(UpdateRecipeIngredientCommand command, CancellationToken ct = default)
    {
        RecipeIngredient? ingredient = await db.RecipeIngredients.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (ingredient is null)
        {
            return Result.Failure(MealErrors.IngredientNotFound);
        }

        IReadOnlyList<ProductRef> products = await productDirectory.GetAsync([ingredient.ProductId], ct);
        if (products.Count == 0)
        {
            return Result.Failure(MealErrors.ProductNotFound);
        }

        if (products[0] is { HasUnit: false })
        {
            return Result.Failure(MealErrors.ProductDefaultUnitMissing);
        }

        if (!products[0].AllowsFractions && command.QuantityPerYield != Math.Truncate(command.QuantityPerYield))
        {
            return Result.Failure(MealErrors.QuantityMustBeInteger);
        }

        Result updateQuantityResult = ingredient.UpdateQuantity(command.QuantityPerYield);
        if (updateQuantityResult.IsFailure)
        {
            return updateQuantityResult.Error;
        }


        await db.SaveChangesAsync(ct);

        return Result.Success();
    }
}
