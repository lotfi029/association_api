using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts.Meals;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Meals;

internal sealed class GetMealValidator : AbstractValidator<GetMealQuery>
{
    public GetMealValidator() => RuleFor(q => q.Id).NotEmpty();
}

/// <summary>Kitchen.Meals.View - H9/N9's own by-id precedent (a GetById beyond the plan's literal
/// text, matching this project's own established convention for a lookup-shaped entity).</summary>
internal sealed class GetMealHandler(KitchenDbContext db, Suppliers.Contracts.ISupplierDirectory suppliers) : IQueryHandler<GetMealQuery, MealDetail>
{
    public async Task<Result<MealDetail>> HandleAsync(GetMealQuery query, CancellationToken ct = default)
    {
        Meal? meal = await db.Meals.FirstOrDefaultAsync(m => m.Id == query.Id, ct);
        if (meal is null)
        {
            return Result.Failure<MealDetail>(MealErrors.NotFound);
        }

        List<RecipeIngredientItem> ingredients = await db.RecipeIngredients
            .Where(r => r.MealId == query.Id && r.IsActive)
            .OrderBy(r => r.ProductId)
            .Select(r => new RecipeIngredientItem(r.Id, r.ProductId, r.QuantityPerYield))
            .ToListAsync(ct);

        Dictionary<Guid, string> names = await Sponsors.NamesAsync(suppliers, [meal.SponsorSupplierId], ct);
        return Result.Success(new MealDetail(
            meal.Id, meal.Code, meal.NameAr, meal.NameEn, meal.YieldServings, meal.ShelfLifeHours, meal.IsActive, ingredients,
            meal.SponsorSupplierId, Sponsors.Name(names, meal.SponsorSupplierId)));
    }
}
