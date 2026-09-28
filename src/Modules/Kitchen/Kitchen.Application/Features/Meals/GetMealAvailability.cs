using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Application.Features.Planning;
using Kitchen.Contracts;
using Kitchen.Contracts.Meals;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Meals;

internal sealed class GetMealAvailabilityValidator : AbstractValidator<GetMealAvailabilityQuery>
{
    public GetMealAvailabilityValidator()
    {
        RuleFor(q => q.MealId).NotEmpty();
        RuleFor(q => q.KitchenId).NotEmpty();
        RuleFor(q => q.Servings).GreaterThan(0).WithMessage("عدد الوجبات يجب أن يكون أكبر من صفر.");
    }
}

/// <summary>Kitchen.Meals.View + the kitchen scope guard. KS-A2 (P6): can this kitchen cook
/// <c>servings</c> of the meal on <c>date</c>? <see cref="RecipeRequirement"/> (the plan's own scaling
/// rule) gives the required quantities; <see cref="KitchenAvailability"/> the rest. An inactive meal is
/// 409 <c>Production.MealInactive</c> - it cannot be planned, so there is nothing to check.</summary>
internal sealed class GetMealAvailabilityHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, IProductDirectory products, TimeProvider timeProvider)
    : IQueryHandler<GetMealAvailabilityQuery, MealAvailability>
{
    public async Task<Result<MealAvailability>> HandleAsync(GetMealAvailabilityQuery query, CancellationToken ct = default)
    {
        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, query.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<MealAvailability>(scope.Error);
        }

        Meal? meal = await db.Meals.AsNoTracking().FirstOrDefaultAsync(m => m.Id == query.MealId, ct);
        if (meal is null)
        {
            return Result.Failure<MealAvailability>(MealErrors.NotFound);
        }

        if (!meal.IsActive)
        {
            return Result.Failure<MealAvailability>(ProductionErrors.MealInactive);
        }

        List<RecipeIngredient> ingredients = await db.RecipeIngredients.AsNoTracking()
            .Where(i => i.MealId == meal.Id && i.IsActive).ToListAsync(ct);
        Dictionary<Guid, decimal> required = RecipeRequirement.For(meal, ingredients, query.Servings);
        IReadOnlyList<IngredientAvailability> lines =
            await KitchenAvailability.ComputeAsync(
                db, kitchenContext, stores, products, query.KitchenId, required, query.Date, OrganizationCalendar.Today(timeProvider), ct);

        IReadOnlyList<KitchenStoreRef> kitchenStores = await stores.GetStoresAsync(query.KitchenId, ct);
        KitchenStoreRef? store = kitchenStores.Count == 1 ? kitchenStores[0] : null;
        return Result.Success(new MealAvailability(
            meal.Id, query.KitchenId, query.Servings, query.Date, KitchenAvailability.StatusOf(lines), kitchenStores.Count > 0,
            store?.WarehouseId, store?.NameAr, lines));
    }
}
