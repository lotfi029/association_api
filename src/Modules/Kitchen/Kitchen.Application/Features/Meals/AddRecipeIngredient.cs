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

internal sealed class AddRecipeIngredientValidator : AbstractValidator<AddRecipeIngredientCommand>
{
    public AddRecipeIngredientValidator()
    {
        RuleFor(c => c.MealId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.QuantityPerYield).GreaterThan(0);
    }
}

/// <summary>Kitchen.Meals.Update. K3: the product must exist, be active, and its unit must allow
/// the given quantity's fractional part - checked through <see cref="IProductDirectory"/> since
/// <c>Product</c>/<c>UnitOfMeasure</c> live in Inventory's own schema. A duplicate active
/// ingredient is checked up front; K1's own partial unique index
/// (<c>UX_RecipeIngredients_MealId_ProductId</c>) is the race backstop, mapped to 409 by
/// <c>GlobalExceptionHandler</c>'s own 23505 handling.</summary>
internal sealed class AddRecipeIngredientHandler(
    KitchenDbContext db, IProductDirectory productDirectory, IUnitCostEstimator estimator, TimeProvider timeProvider)
    : ICommandHandler<AddRecipeIngredientCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddRecipeIngredientCommand command, CancellationToken ct = default)
    {
        bool mealExists = await db.Meals.AnyAsync(m => m.Id == command.MealId, ct);
        if (!mealExists)
        {
            return Result.Failure<Guid>(MealErrors.NotFound);
        }

        IReadOnlyList<ProductRef> products = await productDirectory.GetAsync([command.ProductId], ct);
        if (products.Count == 0)
        {
            return Result.Failure<Guid>(MealErrors.ProductNotFound);
        }

        ProductRef product = products[0];
        if (!product.IsActive)
        {
            return Result.Failure<Guid>(MealErrors.ProductInactive);
        }

        if (!product.AllowsFractions && command.QuantityPerYield != Math.Truncate(command.QuantityPerYield))
        {
            return Result.Failure<Guid>(MealErrors.QuantityMustBeInteger);
        }

        bool duplicate = await db.RecipeIngredients
            .AnyAsync(r => r.MealId == command.MealId && r.ProductId == command.ProductId && r.IsActive, ct);
        if (duplicate)
        {
            return Result.Failure<Guid>(MealErrors.DuplicateIngredient);
        }

        var ingredient = RecipeIngredient.Create(command.MealId, command.ProductId, command.QuantityPerYield);
        db.RecipeIngredients.Add(ingredient);

        await db.SaveChangesAsync(ct);

        // MC-A1 (M3): the recipe changed - snapshot the meal's standard cost.
        await Costing.CostingSnapshots.ForMealsAsync(db, estimator, productDirectory, timeProvider, [command.MealId], ct);
        return Result.Success(ingredient.Id);
    }
}
