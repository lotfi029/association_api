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

internal sealed class RemoveRecipeIngredientValidator : AbstractValidator<RemoveRecipeIngredientCommand>
{
    public RemoveRecipeIngredientValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.Meals.Update. Soft-remove (BR-007) - <c>IsActive = false</c>, which also frees
/// the (MealId, ProductId) slot for a fresh add, matching K1's own partial unique index
/// filter.</summary>
internal sealed class RemoveRecipeIngredientHandler(
    KitchenDbContext db, IProductDirectory productDirectory, IUnitCostEstimator estimator, TimeProvider timeProvider)
    : ICommandHandler<RemoveRecipeIngredientCommand>
{
    public async Task<Result> HandleAsync(RemoveRecipeIngredientCommand command, CancellationToken ct = default)
    {
        RecipeIngredient? ingredient = await db.RecipeIngredients.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (ingredient is null)
        {
            return Result.Failure(MealErrors.IngredientNotFound);
        }

        ingredient.Remove();

        await db.SaveChangesAsync(ct);

        // MC-A1 (M3): the recipe changed - snapshot the meal's standard cost.
        await Costing.CostingSnapshots.ForMealsAsync(db, estimator, productDirectory, timeProvider, [ingredient.MealId], ct);
        return Result.Success();
    }
}
