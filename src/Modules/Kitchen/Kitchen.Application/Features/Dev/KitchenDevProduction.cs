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

            DateOnly date = command.PlannedDate ?? OrganizationCalendar.Today(time);
            Result<ProductionRequest> request = ProductionRequest.Create(
                await DocumentNumbering.NextAsync(db, "kpq_number_seq", "KPQ", 6, ct), "تجهيز تجريبي", season.KitchenId, season.Id, null, date, date, date, null, "dev fixture", employee);
            if (request.IsFailure)
            {
                return request.Error;
            }

            db.ProductionRequests.Add(request.Value!);
            Result<ProductionLine> created = ProductionLine.Create(
                await DocumentNumbering.NextAsync(db, "kpo_number_seq", "KPO", 6, ct), request.Value!, command.MealId, null, null, null,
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
        await db.SaveChangesAsync(ct);

        return new KitchenDevProductionResult(line.RequestId, line.Id, line.Number, line.ProducedServings);
    }
}
