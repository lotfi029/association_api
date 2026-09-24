using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

internal sealed class GetProductionPlanRequirementsValidator : AbstractValidator<GetProductionPlanRequirementsQuery>
{
    public GetProductionPlanRequirementsValidator() => RuleFor(q => q.PlanId).NotEmpty();
}

/// <summary>Kitchen.Plans.View. D-KIT-21: requirements can be viewed in any plan status - only an
/// in-scope read check, never writable. D-KIT-14's own ceil rule, summed across every plan line
/// sharing an ingredient product; a <c>KitchenStock</c> lot already expired as of the plan's own
/// <see cref="ProductionPlan.PlanDate"/> is excluded from <c>AvailableQty</c> - an expired lot
/// counts as unavailable.</summary>
internal sealed class GetProductionPlanRequirementsHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetProductionPlanRequirementsQuery, IReadOnlyList<ProductionPlanRequirementItem>>
{
    public async Task<Result<IReadOnlyList<ProductionPlanRequirementItem>>> HandleAsync(GetProductionPlanRequirementsQuery query, CancellationToken ct = default)
    {
        ProductionPlan? plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == query.PlanId, ct);
        if (plan is null)
        {
            return Result.Failure<IReadOnlyList<ProductionPlanRequirementItem>>(PlanErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, plan.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<ProductionPlanRequirementItem>>(scope.Error);
        }

        List<ProductionPlanLine> lines = await db.ProductionPlanLines.Where(l => l.PlanId == plan.Id).ToListAsync(ct);
        if (lines.Count == 0)
        {
            return Result.Success<IReadOnlyList<ProductionPlanRequirementItem>>([]);
        }

        Guid[] mealIds = [.. lines.Select(l => l.MealId).Distinct()];
        Dictionary<Guid, Meal> meals = await db.Meals.Where(m => mealIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, ct);
        List<RecipeIngredient> ingredients = await db.RecipeIngredients.Where(i => mealIds.Contains(i.MealId) && i.IsActive).ToListAsync(ct);

        Dictionary<Guid, decimal> required = [];
        foreach (ProductionPlanLine line in lines)
        {
            if (!meals.TryGetValue(line.MealId, out Meal? meal))
            {
                continue;
            }

            decimal scale = Math.Ceiling((decimal)line.PlannedServings / meal.YieldServings);
            foreach (RecipeIngredient ingredient in ingredients.Where(i => i.MealId == line.MealId))
            {
                decimal need = scale * ingredient.QuantityPerYield;
                required[ingredient.ProductId] = required.TryGetValue(ingredient.ProductId, out decimal existing) ? existing + need : need;
            }
        }

        Guid[] productIds = [.. required.Keys];
        var stockRows = await db.KitchenStock
            .Where(s => s.KitchenId == plan.KitchenId && productIds.Contains(s.ProductId))
            .Select(s => new { s.ProductId, s.Quantity, s.ExpiryDate })
            .ToListAsync(ct);

        Dictionary<Guid, decimal> available = [];
        foreach (var row in stockRows)
        {
            bool expired = row.ExpiryDate is { } expiry && expiry < plan.PlanDate;
            if (expired)
            {
                continue;
            }

            available[row.ProductId] = available.TryGetValue(row.ProductId, out decimal existing) ? existing + row.Quantity : row.Quantity;
        }

        List<ProductionPlanRequirementItem> items = [.. required.Select(kv =>
        {
            decimal avail = available.TryGetValue(kv.Key, out decimal a) ? a : 0;
            decimal shortfall = Math.Max(0, kv.Value - avail);
            return new ProductionPlanRequirementItem(kv.Key, kv.Value, avail, shortfall);
        })];

        return Result.Success<IReadOnlyList<ProductionPlanRequirementItem>>(items);
    }
}
