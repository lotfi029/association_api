using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Masters;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// KV2-K6 (BRD PQ-7, PQ-10, R5): approve every Draft line of the request.
/// <list type="bullet">
/// <item>The line's ingredients are copied from its recipe version in stock units (planned total and per serving), and the version
/// is frozen (RC-4: a version used by production never changes).</item>
/// <item>The estimated cost is frozen at the V3 rates (Σ planned total × rate; items with no rate are unvalued) with the estimated
/// ready date (today when the store already covers it).</item>
/// <item>A linked Approved operational plan goes InProgress.</item>
/// <item>Readiness runs for the kitchen; the response carries each approved line's supply plan (the split, SU-1).</item>
/// </list>
/// Lock order: the kitchen row (scope gate) → the readiness lock → the writes.
/// </summary>
internal sealed class ApproveProductionRequestHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    IUnitCostEstimator estimator, TimeProvider time) : ICommandHandler<ApproveProductionRequestCommand, IReadOnlyList<LineSupplyPlan>>
{
    public async Task<Result<IReadOnlyList<LineSupplyPlan>>> HandleAsync(ApproveProductionRequestCommand command, CancellationToken ct = default)
    {
        ProductionRequest? request = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (request is null)
        {
            return ProductionRequestErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        await KitchenReadinessLock.AcquireAsync(db, request.KitchenId, ct);
        List<ProductionLine> lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext)
            .Where(l => l.RequestId == request.Id && l.Status == ProductionLineStatus.Draft).OrderBy(l => l.Number).ToListAsync(ct);
        if (lines.Count == 0)
        {
            return ProductionRequestErrors.NoLines;
        }

        KitchenStoreInfo? store = await stock.GetStoreAsync(request.KitchenId, ct);
        if (store is null)
        {
            return SupplyErrors.StoreMissing;
        }

        List<Guid> versionIds = [.. lines.Select(l => l.RecipeVersionId).Distinct()];
        // KV2-RV (26): the versions are locked before their ingredients are copied (an edit holds the same row).
        Guid[] lockIds = [.. versionIds.Order()];
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM kit.\"RecipeVersions\" WHERE \"Id\" = ANY({lockIds}) ORDER BY \"Id\" FOR UPDATE").ToListAsync(ct);
        Dictionary<Guid, RecipeVersion> versions = await db.RecipeVersions.Where(v => versionIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
        List<RecipeVersionIngredient> recipe = await db.RecipeVersionIngredients.AsNoTracking().Where(i => versionIds.Contains(i.VersionId)).ToListAsync(ct);
        // KD-8: the line estimate uses the request's one price rule (override → the kitchen store's average → estimate).
        Dictionary<Guid, (decimal? Price, string Source)> prices = await RequestMaterialsPlanner.PricesAsync(
            db, stock, estimator, request.Id, store.WarehouseId, [.. recipe.Select(i => i.ItemId).Distinct()], ct);
        DateTime now = time.GetUtcNow().UtcDateTime;
        DateOnly today = OrganizationCalendar.Today(time);
        Guid? employee = ProductionRules.Employee(currentUser);

        foreach (ProductionLine line in lines)
        {
            RecipeVersion version = versions[line.RecipeVersionId];
            List<RecipeVersionIngredient> rows = [.. recipe.Where(i => i.VersionId == version.Id)];
            if (rows.Count == 0)
            {
                return RecipeErrors.NoIngredients;
            }

            decimal? cost = null;
            foreach (IGrouping<Guid, RecipeVersionIngredient> item in rows.GroupBy(r => r.ItemId))
            {
                decimal total = version.Requirement(item.Sum(r => r.StockQty), line.PlannedServings);
                Result<ProductionLineIngredient> ingredient = ProductionLineIngredient.Create(line.Id, item.Key, total, line.PlannedServings, false, null, false);
                if (ingredient.IsFailure)
                {
                    return ingredient.Error;
                }

                db.ProductionLineIngredients.Add(ingredient.Value!);
                if (prices.GetValueOrDefault(item.Key).Price is { } rate)
                {
                    cost = (cost ?? 0) + total * rate;
                }
            }

            if (!version.IsFrozen)
            {
                version.Freeze(now);
            }

            Result approved = line.Approve(cost, null, now);
            if (approved.IsFailure)
            {
                return approved.Error;
            }

            if (line.OperationalPlanId is { } planId)
            {
                OperationalPlan? plan = await db.OperationalPlans.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(p => p.Id == planId, ct);
                if (plan is { Status: OperationalPlanStatus.Approved })
                {
                    plan.MarkInProgress();
                    db.OperationalPlanHistory.Add(OperationalPlanHistory.Record(plan.Id, OperationalPlanStatus.Approved, plan.Status, line.Number, employee, now));
                }
            }
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, request.KitchenId, ct);
        await db.SaveChangesAsync(ct);

        // KD-2: the transfers for what the warehouses hold and one draft purchase order for the rest.
        if (command.Supply)
        {
            Result supplied = await RequestSupply.CreateAsync(db, stock, purchaseOrders, estimator, request, lines, time, ct);
            if (supplied.IsFailure)
            {
                return supplied.Error;
            }
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, request.KitchenId, ct);
        foreach (ProductionLine line in lines.Where(l => l.Status == ProductionLineStatus.Ready))
        {
            line.SetEstReadyDate(today);
        }

        await db.SaveChangesAsync(ct);
        List<LineSupplyPlan> plans = [];
        foreach (ProductionLine line in lines)
        {
            Result<LineSupplyPlan> plan = await SupplyPlanner.BuildAsync(db, stock, purchaseOrders, line, ct);
            if (plan.IsSuccess)
            {
                plans.Add(plan.Value! with { Items = [.. plan.Value!.Items.Select(i => CostVisibility.Redact(i, CostVisibility.Visible(currentUser)))] });
            }
        }

        return plans;
    }
}
