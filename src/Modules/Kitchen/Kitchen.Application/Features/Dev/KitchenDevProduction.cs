using BuildingBlocks;
using BuildingBlocks.Messaging;
using Kitchen.Application.Features.Planning;
using Kitchen.Contracts;
using Kitchen.Contracts.Dev;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Planning;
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

        Season? season = await db.Seasons.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(s => s.Id == command.SeasonId, ct);
        if (season is null)
        {
            return SeasonErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, season.KitchenId, ct, allowInactive: true);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        await KitchenReadinessLock.AcquireAsync(db, season.KitchenId, ct);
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

            if (command.OperationalPlanId is { } planId
                && !await db.OperationalPlans.ApplyKitchenScope(kitchenContext).AnyAsync(p => p.Id == planId && p.MealId == command.MealId && p.SeasonId == season.Id, ct))
            {
                return LineErrors.PlanMismatch;
            }

            Result<SeasonMealPlan> mp = await MealPlans.EnsureAsync(db, season, command.MealId, employee, now, ct);
            if (mp.IsFailure)
            {
                return mp.Error;
            }

            DateOnly date = command.PlannedDate ?? OrganizationCalendar.Today(time);
            Result<ProductionRequest> request = ProductionRequest.Create(
                await DocumentNumbering.NextAsync(db, "kpq_number_seq", "KPQ", 6, ct), "تجهيز تجريبي", season.KitchenId, season.Id, null, date, date, date, null, "dev fixture", employee);
            if (request.IsFailure)
            {
                return request.Error;
            }

            db.ProductionRequests.Add(request.Value!);
            Result<ProductionLine> created = ProductionLine.Create(
                await DocumentNumbering.NextAsync(db, "kpo_number_seq", "KPO", 6, ct), request.Value!, command.MealId, mp.Value!.Id, command.OperationalPlanId, null,
                recipe.Value, command.Servings, date);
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
        if (line.OperationalPlanId is { } linked)
        {
            OperationalPlan? plan = await db.OperationalPlans.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(p => p.Id == linked, ct);
            if (plan is { Status: OperationalPlanStatus.Approved })
            {
                plan.MarkInProgress();
                db.OperationalPlanHistory.Add(OperationalPlanHistory.Record(plan.Id, OperationalPlanStatus.Approved, plan.Status, null, employee, now));
            }
        }

        await db.SaveChangesAsync(ct);
        if (line.OperationalPlanId is { } toCheck)
        {
            await PlanEvaluator.ReevaluateAsync(db, [toCheck], employee, now, ct);
            await db.SaveChangesAsync(ct);
        }

        return new KitchenDevProductionResult(line.RequestId, line.Id, line.Number, line.ProducedServings);
    }
}
