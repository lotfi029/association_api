using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

internal sealed class GenerateProductionOrdersValidator : AbstractValidator<GenerateProductionOrdersCommand>
{
    public GenerateProductionOrdersValidator() => RuleFor(c => c.PlanId).NotEmpty();
}

/// <summary>Kitchen.Plans.Approve. D-KIT-21/R4: Approved-only. Generates a Draft
/// <c>ProductionOrder</c> for every plan line that has no live (non-Cancelled) order yet - K1's
/// own partial unique index on <c>ProductionOrders(PlanLineId) WHERE PlanLineId IS NOT NULL AND
/// Status &lt;&gt; Cancelled</c> is what "live" means here, so cancelling a generated order frees
/// its own line for a later regeneration without this handler needing its own duplicate-tracking
/// logic. `409 Plan.NothingToGenerate` when every line already has one.</summary>
internal sealed class GenerateProductionOrdersHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<GenerateProductionOrdersCommand, IReadOnlyList<Guid>>
{
    public async Task<Result<IReadOnlyList<Guid>>> HandleAsync(GenerateProductionOrdersCommand command, CancellationToken ct = default)
    {
        ProductionPlan? plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == command.PlanId, ct);
        if (plan is null)
        {
            return Result.Failure<IReadOnlyList<Guid>>(PlanErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, plan.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(scope.Error);
        }

        if (plan.Status != ProductionPlanStatus.Approved)
        {
            return Result.Failure<IReadOnlyList<Guid>>(PlanErrors.NotApproved);
        }

        List<ProductionPlanLine> lines = await db.ProductionPlanLines.Where(l => l.PlanId == plan.Id).ToListAsync(ct);
        Guid[] lineIds = [.. lines.Select(l => l.Id)];

        Guid[] linesWithLiveOrders = await db.ProductionOrders
            .Where(o => o.PlanLineId != null && lineIds.Contains(o.PlanLineId!.Value) && o.Status != ProductionOrderStatus.Cancelled)
            .Select(o => o.PlanLineId!.Value)
            .ToArrayAsync(ct);

        List<ProductionPlanLine> toGenerate = [.. lines.Where(l => !linesWithLiveOrders.Contains(l.Id))];
        if (toGenerate.Count == 0)
        {
            return Result.Failure<IReadOnlyList<Guid>>(PlanErrors.NothingToGenerate);
        }

        Guid[] mealIds = [.. toGenerate.Select(l => l.MealId).Distinct()];
        Dictionary<Guid, Meal> meals = await db.Meals.Where(m => mealIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, ct);
        List<RecipeIngredient> ingredients = await db.RecipeIngredients.Where(i => mealIds.Contains(i.MealId) && i.IsActive).ToListAsync(ct);

        List<Guid> createdOrderIds = [];
        foreach (ProductionPlanLine line in toGenerate)
        {
            if (!meals.TryGetValue(line.MealId, out Meal? meal))
            {
                return Result.Failure<IReadOnlyList<Guid>>(PlanErrors.MealNotFound);
            }

            // KFIX-1/F7: all-or-nothing across the batch, matching this handler's existing
            // all-or-nothing shape for a missing meal - generating orders for a FUTURE cook
            // against a deactivated recipe is rejected, the same reasoning as AddProductionPlanLine.
            if (!meal.IsActive)
            {
                return Result.Failure<IReadOnlyList<Guid>>(ProductionErrors.MealInactive);
            }

            string number = await DocumentNumbering.NextAsync(db, "kpo_number_seq", "KPO", 6, ct);
            var order = ProductionOrder.Create(number, plan.KitchenId, line.MealId, line.Id, line.PlannedServings);
            db.ProductionOrders.Add(order);
            createdOrderIds.Add(order.Id);

            decimal scale = Math.Ceiling((decimal)line.PlannedServings / meal.YieldServings);
            foreach (RecipeIngredient ingredient in ingredients.Where(i => i.MealId == line.MealId))
            {
                decimal plannedQty = scale * ingredient.QuantityPerYield;
                db.ProductionOrderLines.Add(ProductionOrderLine.Create(order.Id, ingredient.ProductId, plannedQty));
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success<IReadOnlyList<Guid>>(createdOrderIds);
    }
}
