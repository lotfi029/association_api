using BuildingBlocks;
using BuildingBlocks.Messaging;
using Kitchen.Application.Features.Production;
using Kitchen.Contracts;
using Kitchen.Contracts.Dev;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Dev;

/// <summary>KV2-K5 (D-13, Development only): see <see cref="KitchenDevProductionCommand"/>. Never mapped outside Development.</summary>
internal sealed class KitchenDevProductionHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<KitchenDevProductionCommand, KitchenDevProductionResult>
{
    public async Task<Result<KitchenDevProductionResult>> HandleAsync(KitchenDevProductionCommand command, CancellationToken ct = default)
    {
        if (command.Servings <= 0)
        {
            return RunErrors.ServingsRequired;
        }

        await KitchenReadinessLock.AcquireAsync(db, ct);
        DateTime now = time.GetUtcNow().UtcDateTime;
        Guid? employee = PlanningRules.Employee(currentUser);
        ProductionLine? line;
        if (command.LineId is { } lineId)
        {
            line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == lineId, ct);
            if (line is null)
            {
                return LineErrors.NotFound;
            }
        }
        else
        {
            Result<Meal> meal = await PlanningRules.ActiveMealAsync(db, command.MealId, ct);
            if (meal.IsFailure)
            {
                return meal.Error;
            }

            Guid? recipe = await db.RecipeVersions.Where(r => r.MealId == command.MealId && r.IsActive).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
            if (recipe is null)
            {
                return LineErrors.NoRecipe;
            }

            DateOnly date = command.PlannedDate ?? OrganizationCalendar.Today(time);
            Result<ProductionLine> created = ProductionLine.Create(
                await DocumentNumbering.NextAsync(db, "kpo_number_seq", "KPO", 6, ct), command.MealId, null,
                recipe.Value, command.Servings, date, null, null, "تجهيز تجريبي");
            if (created.IsFailure)
            {
                return created.Error;
            }

            line = created.Value!;
            Result approved = line.Approve(null, date, now);
            if (approved.IsFailure)
            {
                return approved.Error;
            }

            db.ProductionLines.Add(line);
        }

        line.RunConfirmed(command.Servings, now);
        line.ChangeStatus(line.ProducedServings >= line.PlannedServings ? ProductionLineStatus.Produced : ProductionLineStatus.PartiallyProduced, "بيانات تجربة (تطوير)", bySystem: true);
        await db.SaveChangesAsync(ct);

        return new KitchenDevProductionResult(line.Id, line.Number, line.ProducedServings);
    }
}
