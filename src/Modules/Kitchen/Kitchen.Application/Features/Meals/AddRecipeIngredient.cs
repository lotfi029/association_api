using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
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
        // RV4 (KIT-L3): numeric(18,3) - 0.0004 passed GreaterThan(0), was stored as 0.000 and 500'd at confirm.
        RuleFor(c => c.QuantityPerYield).GreaterThan(0).PrecisionScale(18, 3, true).LessThanOrEqualTo(1_000_000_000m)
            .WithMessage("الكمية يجب أن تكون أكبر من صفر، بثلاث خانات عشرية على الأكثر، ولا تتجاوز مليار.");
    }
}

/// <summary>Kitchen.Meals.Update. K3: the product must exist, be active, and its unit must allow
/// the given quantity's fractional part - checked through <see cref="IProductDirectory"/> since
/// <c>Product</c>/<c>UnitOfMeasure</c> live in Inventory's own schema. A duplicate active
/// ingredient is checked up front; K1's own partial unique index
/// (<c>UX_RecipeIngredients_MealId_ProductId</c>) is the race backstop, mapped to 409 by
/// <c>GlobalExceptionHandler</c>'s own 23505 handling.</summary>
internal sealed class AddRecipeIngredientHandler(
    KitchenDbContext db, IProductDirectory productDirectory)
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

        if (products[0] is { HasUnit: false })
        {
            return Result.Failure<Guid>(MealErrors.ProductDefaultUnitMissing);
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

        Result<RecipeIngredient> ingredientResult = RecipeIngredient.Create(command.MealId, command.ProductId, command.QuantityPerYield).AddTo(db.RecipeIngredients);
        if (ingredientResult.IsFailure)
        {
            return ingredientResult.Error;
        }

        RecipeIngredient ingredient = ingredientResult.Value!;

        await db.SaveChangesAsync(ct);

        return Result.Success(ingredient.Id);
    }
}
