using BuildingBlocks;
using Kitchen.Application.Features.Planning;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Masters;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Production;

/// <summary>KV2-K6: the rules shared by the request / line handlers.</summary>
internal static class ProductionRules
{
    public const int MaxServings = 1_000_000;

    /// <summary>PQ-5: a request's status, derived from its lines.</summary>
    public static ProductionRequestStatus Derive(IReadOnlyCollection<(ProductionLineStatus Status, int RunCount)> lines)
    {
        List<(ProductionLineStatus Status, int RunCount)> live = [.. lines.Where(l => l.Status != ProductionLineStatus.Cancelled)];
        if (lines.Count == 0 || lines.All(l => l.Status == ProductionLineStatus.Draft))
        {
            return lines.Count > 0 && live.Count == 0 ? ProductionRequestStatus.Cancelled : ProductionRequestStatus.Draft;
        }

        if (live.Count == 0)
        {
            return ProductionRequestStatus.Cancelled;
        }

        if (live.All(l => l.Status is ProductionLineStatus.Produced or ProductionLineStatus.ClosedShort))
        {
            return live.All(l => l.Status == ProductionLineStatus.Produced) ? ProductionRequestStatus.Completed : ProductionRequestStatus.PartiallyCompleted;
        }

        return live.Any(l => l.RunCount > 0) ? ProductionRequestStatus.InProgress : ProductionRequestStatus.Approved;
    }

    /// <summary>Loads a line for a write: in scope (404) and its kitchen writable (404 / 409 inactive).</summary>
    public static async Task<Result<ProductionLine>> LineForWriteAsync(KitchenDbContext db, IKitchenContext kitchenContext, Guid id, CancellationToken ct)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == id, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.KitchenId, ct);
        return scope.IsFailure ? scope.Error : line;
    }

    public static async Task<Result<ProductionRequest>> RequestForWriteAsync(KitchenDbContext db, IKitchenContext kitchenContext, Guid id, CancellationToken ct)
    {
        ProductionRequest? request = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (request is null)
        {
            return ProductionRequestErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        return scope.IsFailure ? scope.Error : request;
    }

    /// <summary>The recipe version a line uses: the given one (of the meal), else the meal's current version.</summary>
    public static async Task<Result<Guid>> RecipeAsync(KitchenDbContext db, Guid mealId, Guid? versionId, CancellationToken ct)
    {
        if (versionId is { } v)
        {
            return await db.RecipeVersions.AnyAsync(r => r.Id == v && r.MealId == mealId, ct) ? v : RecipeErrors.NotFound;
        }

        Guid? current = await db.RecipeVersions.Where(r => r.MealId == mealId && r.IsActive).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
        return current is { } c ? c : LineErrors.NoRecipe;
    }

    /// <summary>PQ-3: an operational plan a line may link to - the same meal and season, not ended.</summary>
    public static async Task<Result> PlanLinkAsync(KitchenDbContext db, IKitchenContext kitchenContext, Guid? planId, Guid mealId, Guid seasonId, CancellationToken ct)
    {
        if (planId is not { } p)
        {
            return Result.Success();
        }

        bool ok = await db.OperationalPlans.ApplyKitchenScope(kitchenContext).AnyAsync(
            x => x.Id == p && x.MealId == mealId && x.SeasonId == seasonId
                && (x.Status == OperationalPlanStatus.Draft || x.Status == OperationalPlanStatus.Approved || x.Status == OperationalPlanStatus.InProgress),
            ct);
        return ok ? Result.Success() : LineErrors.PlanMismatch;
    }

#pragma warning disable AMS0002 // stages the Add of a line under a request the caller already loaded through its kitchen gate
    /// <summary>PQ-2/PQ-3: stages one Draft line of the request (meal active, recipe, plan link, sponsor, meal plan auto-created).</summary>
    public static async Task<Result<ProductionLine>> NewLineAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers, ProductionRequest request, NewProductionLine input, Guid? employeeId,
        DateTime nowUtc, CancellationToken ct)
    {
        Result<Meal> meal = await PlanningRules.ActiveMealAsync(db, input.MealId, ct);
        if (meal.IsFailure)
        {
            return meal.Error;
        }

        Result<Guid> recipe = await RecipeAsync(db, input.MealId, input.RecipeVersionId, ct);
        if (recipe.IsFailure)
        {
            return recipe.Error;
        }

        Result plan = await PlanLinkAsync(db, kitchenContext, input.OperationalPlanId, input.MealId, request.SeasonId, ct);
        if (plan.IsFailure)
        {
            return plan.Error;
        }

        if (!await Sponsors.IsActiveAsync(suppliers, input.SponsorSupplierId, ct))
        {
            return MealErrors.SponsorNotFound;
        }

        Season season = await db.Seasons.ApplyKitchenScope(kitchenContext).FirstAsync(s => s.Id == request.SeasonId, ct);
        Result<SeasonMealPlan> mp = await MealPlans.EnsureAsync(db, season, input.MealId, employeeId, nowUtc, ct);
        if (mp.IsFailure)
        {
            return mp.Error;
        }

        string number = await DocumentNumbering.NextAsync(db, "kpo_number_seq", "KPO", 6, ct);
        Result<ProductionLine> line = ProductionLine.Create(
            number, request, input.MealId, mp.Value!.Id, input.OperationalPlanId, input.SponsorSupplierId, recipe.Value, input.Servings, input.PlannedDate, input.NameAr);
        if (line.IsSuccess)
        {
            db.ProductionLines.Add(line.Value!);
        }

        return line;
    }
#pragma warning restore AMS0002

    public static Guid? Employee(ICurrentUser user) => Guid.TryParse(user.UserId, out Guid id) ? id : null;
}

/// <summary>KV2-K6: the line rows of the reads (meal, plan and recipe names in a fixed number of queries).</summary>
internal static class ProductionReads
{
    public static async Task<List<ProductionLineSummary>> LinesAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IQueryable<ProductionLine> lines, CancellationToken ct)
    {
        List<ProductionLine> rows = await lines.AsNoTracking().OrderBy(l => l.PlannedDate).ThenBy(l => l.Number).ToListAsync(ct);
        List<Guid> meals = [.. rows.Select(l => l.MealId).Distinct()];
        List<Guid> plans = [.. rows.Where(l => l.OperationalPlanId != null).Select(l => l.OperationalPlanId!.Value).Distinct()];
        List<Guid> versions = [.. rows.Select(l => l.RecipeVersionId).Distinct()];
        Dictionary<Guid, string> mealNames = await db.Meals.AsNoTracking().Where(m => meals.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        Dictionary<Guid, string> planNumbers = await db.OperationalPlans.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(p => plans.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Number, ct);
        Dictionary<Guid, string> codes = await db.RecipeVersions.AsNoTracking().Where(v => versions.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Code, ct);
        List<Guid> requestIds = [.. rows.Select(l => l.RequestId).Distinct()];
        Dictionary<Guid, string> requestNames = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(r => requestIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.NameAr, ct);
        return [.. rows.Select(l => new ProductionLineSummary(
            l.Id, l.Number, l.RequestId, l.MealId, mealNames.GetValueOrDefault(l.MealId), l.MealPlanId, l.OperationalPlanId,
            l.OperationalPlanId is { } p ? planNumbers.GetValueOrDefault(p) : null, l.SponsorSupplierId, l.RecipeVersionId, codes.GetValueOrDefault(l.RecipeVersionId),
            l.PlannedServings, l.ProducedServings, l.OpenServings, l.PlannedDate, l.Status.ToString(), l.ClosedReason, l.EstCost, l.EstPerServing, l.EstReadyDate,
            l.ApprovedAtUtc, l.RunCount, l.NameAr, requestNames.GetValueOrDefault(l.RequestId)))];
    }
}
