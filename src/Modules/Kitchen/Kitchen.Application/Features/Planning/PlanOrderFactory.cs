using BuildingBlocks.Persistence;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

/// <summary>The orders one batch of plan lines turns into, not yet added to the context.</summary>
internal sealed record PlanOrderBatch(IReadOnlyList<ProductionOrder> Orders, IReadOnlyList<ProductionOrderLine> Lines);

/// <summary>KW-A: <c>GenerateProductionOrders</c>' own creation loop, extracted unchanged so
/// release (K4) and generate-orders share one copy - meal checks (missing → <c>Plan.MealNotFound</c>,
/// inactive → <c>Production.MealInactive</c>, all-or-nothing, KFIX-1/F7), <c>KPO_</c> numbering and
/// D-KIT-14's ceil-scaled recipe lines. It only BUILDS the orders and lines: the caller adds them to
/// <see cref="KitchenDbContext"/>, so this helper reads only <c>Meals</c>/<c>RecipeIngredients</c>
/// and needs no AMS0002 gate or pragma (the caller holds the kitchen scope check).</summary>
internal static class PlanOrderFactory
{
    public static async Task<Result<PlanOrderBatch>> CreateAsync(
        KitchenDbContext db, ProductionPlan plan, IReadOnlyList<ProductionPlanLine> lines, CancellationToken ct)
    {
        Guid[] mealIds = [.. lines.Select(l => l.MealId).Distinct()];
        Dictionary<Guid, Meal> meals = await db.Meals.Where(m => mealIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, ct);
        List<RecipeIngredient> ingredients = await db.RecipeIngredients.Where(i => mealIds.Contains(i.MealId) && i.IsActive).ToListAsync(ct);

        List<ProductionOrder> orders = [];
        List<ProductionOrderLine> orderLines = [];
        foreach (ProductionPlanLine line in lines)
        {
            if (!meals.TryGetValue(line.MealId, out Meal? meal))
            {
                return Result.Failure<PlanOrderBatch>(PlanErrors.MealNotFound);
            }

            // KFIX-1/F7: all-or-nothing across the batch - generating orders for a FUTURE cook
            // against a deactivated recipe is rejected, the same reasoning as AddProductionPlanLine.
            if (!meal.IsActive)
            {
                return Result.Failure<PlanOrderBatch>(ProductionErrors.MealInactive);
            }

            string number = await DocumentNumbering.NextAsync(db, "kpo_number_seq", "KPO", 6, ct);
            Result<ProductionOrder> orderResult = ProductionOrder.Create(number, plan.KitchenId, line.MealId, line.Id, line.PlannedServings);
            if (orderResult.IsFailure)
            {
                return orderResult.Error;
            }

            ProductionOrder order = orderResult.Value!;
            order.SetSponsor(meal.SponsorSupplierId); // KS-A2 (P2): copied from the meal
            orders.Add(order);

            foreach ((Guid productId, decimal plannedQty) in RecipeRequirement.For(meal, ingredients, line.PlannedServings))
            {
                Result<ProductionOrderLine> orderLine = ProductionOrderLine.Create(order.Id, productId, plannedQty);
                if (orderLine.IsFailure)
                {
                    return orderLine.Error;
                }

                orderLines.Add(orderLine.Value!);
            }
        }

        return Result.Success(new PlanOrderBatch(orders, orderLines));
    }
}
