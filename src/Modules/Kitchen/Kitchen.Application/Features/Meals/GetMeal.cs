using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Application.Features.Extras;
using Kitchen.Contracts;
using Kitchen.Contracts.Meals;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Meals;

internal sealed class GetMealValidator : AbstractValidator<GetMealQuery>
{
    public GetMealValidator() => RuleFor(q => q.Id).NotEmpty();
}

/// <summary>Kitchen.Meals.View - H9/N9's own by-id precedent (a GetById beyond the plan's literal
/// text, matching this project's own established convention for a lookup-shaped entity).</summary>
internal sealed class GetMealHandler(
    KitchenDbContext db, Suppliers.Contracts.ISupplierDirectory suppliers, IKitchenContext kitchenContext, IProductDirectory products,
    TimeProvider timeProvider) : IQueryHandler<GetMealQuery, MealDetail>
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

        // KX (X-D11): the one repeat rule, over the extras of the caller's kitchens, as of now.
        Dictionary<(Guid MealId, Guid ProductId), int> repeats = await ExtraRepeats.CountsAsync(
            db.ProductionExtras.AsNoTracking().ApplyKitchenScope(kitchenContext).Where(e => e.MealId == meal.Id), timeProvider.GetUtcNow().UtcDateTime, ct);
        List<(Guid ProductId, int Count)> frequent = [.. repeats.Where(r => r.Value >= ExtraRepeats.Threshold).Select(r => (r.Key.ProductId, r.Value))];
        Dictionary<Guid, ProductRef> frequentProducts = frequent.Count == 0
            ? []
            : (await products.GetAsync([.. frequent.Select(f => f.ProductId)], ct)).ToDictionary(p => p.Id);
        List<FrequentExtraItem> frequentExtras = [.. frequent
            .Select(f => new FrequentExtraItem(f.ProductId, frequentProducts.GetValueOrDefault(f.ProductId)?.NameAr ?? string.Empty, f.Count))
            .OrderByDescending(f => f.Count).ThenBy(f => f.ProductNameAr, StringComparer.Ordinal).ThenBy(f => f.ProductId)];

        return Result.Success(new MealDetail(
            meal.Id, meal.Code, meal.NameAr, meal.NameEn, meal.YieldServings, meal.ShelfLifeHours, meal.IsActive, ingredients,
            meal.SponsorSupplierId, Sponsors.Name(names, meal.SponsorSupplierId), frequentExtras));
    }
}
