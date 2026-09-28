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
        RuleFor(c => c.QuantityPerYield).GreaterThan(0);
    }
}

/// <summary>Kitchen.Meals.Update. Re-checks the product's own unit-fraction rule against the new
/// quantity - the product itself cannot have changed (an ingredient row never repoints to a
/// different product), but the quantity can.</summary>
internal sealed class UpdateRecipeIngredientQuantityHandler(
    KitchenDbContext db, IProductDirectory productDirectory, IUnitCostEstimator estimator, TimeProvider timeProvider)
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

        if (!products[0].AllowsFractions && command.QuantityPerYield != Math.Truncate(command.QuantityPerYield))
        {
            return Result.Failure(MealErrors.QuantityMustBeInteger);
        }

        ingredient.UpdateQuantity(command.QuantityPerYield);

        await db.SaveChangesAsync(ct);

        // MC-A1 (M3): the recipe changed - snapshot the meal's standard cost.
        await Costing.CostingSnapshots.ForMealsAsync(db, estimator, productDirectory, timeProvider, [ingredient.MealId], ct);
        return Result.Success();
    }
}
