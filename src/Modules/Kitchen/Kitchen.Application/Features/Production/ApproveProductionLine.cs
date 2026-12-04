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
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// PWK D5/D6: approve one Draft line (the line-create permission; the creator may approve).
/// <list type="bullet">
/// <item>The line needs a fund and a warehouse (409 <c>Line.SourcesRequired</c>).</item>
/// <item>Its ingredients are copied from the recipe version in stock units and the version is frozen (RC-4).</item>
/// <item>The estimated cost is frozen at the kitchen store's rate, else the estimate (<see cref="LineMaterialsPlanner.PricesAsync"/>).</item>
/// <item>D6: the kitchen store's free extra is given first (first approved, first served, <see cref="LineReadiness.AllocateAsync"/>);
/// what is still missing is taken from the line's own warehouse by one transfer into the store, attributed to the line
/// (<c>Received</c> movements). The rest is to buy (a PO from the line, D8).</item>
/// </list>
/// Lock order: the readiness lock → the recipe version row → the writes.
/// </summary>
internal sealed class ApproveProductionLineHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    IUnitCostEstimator estimator, TimeProvider time) : ICommandHandler<ApproveProductionLineCommand, LineSupplyPlan>
{
    public const string ApprovalRefType = "KitchenLineApproval";

    public async Task<Result<LineSupplyPlan>> HandleAsync(ApproveProductionLineCommand command, CancellationToken ct = default)
    {
        await KitchenReadinessLock.AcquireAsync(db, ct);
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        if (line.Status != ProductionLineStatus.Draft)
        {
            return LineErrors.NotDraft;
        }

        if (line.FundId is null || line.WarehouseId is null)
        {
            return LineErrors.SourcesRequired;
        }

        KitchenStoreInfo? store = await stock.GetStoreAsync(ct);
        if (store is null)
        {
            return SupplyErrors.StoreMissing;
        }

        // KV2-RV (26): the version is locked before its ingredients are copied (an edit holds the same row).
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM kit.\"RecipeVersions\" WHERE \"Id\" = {line.RecipeVersionId} FOR UPDATE").ToListAsync(ct);
        RecipeVersion? version = await db.RecipeVersions.FirstOrDefaultAsync(v => v.Id == line.RecipeVersionId, ct);
        if (version is null)
        {
            return RecipeErrors.NotFound;
        }

        List<RecipeVersionIngredient> rows = await db.RecipeVersionIngredients.AsNoTracking().Where(i => i.VersionId == version.Id).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return RecipeErrors.NoIngredients;
        }

        Dictionary<Guid, (decimal? Price, string Source)> prices = await LineMaterialsPlanner.PricesAsync(
            stock, estimator, store.WarehouseId, [.. rows.Select(i => i.ItemId).Distinct()], ct);
        DateTime now = time.GetUtcNow().UtcDateTime;
        DateOnly today = OrganizationCalendar.Today(time);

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

        Result approved = line.Approve(cost, null, now, ProductionRules.Employee(currentUser));
        if (approved.IsFailure)
        {
            return approved.Error;
        }

        await db.SaveChangesAsync(ct);

        // D6: what the kitchen store's extra doesn't cover comes from the line's warehouse (as much as it holds).
        Dictionary<Guid, LineSupplyState> states = await LineReadiness.AllocateAsync(db, stock, purchaseOrders, store.WarehouseId, null, ct);
        if (states.TryGetValue(line.Id, out LineSupplyState? state) && line.WarehouseId != store.WarehouseId)
        {
            List<LineItemSupply> missing = [.. state.Items.Where(i => i.Need > 0)];
            if (missing.Count > 0)
            {
                var balances = (await stock.GetWarehouseBalancesAsync([.. missing.Select(i => i.ItemId)], ct))
                    .Where(b => b.WarehouseId == line.WarehouseId).ToDictionary(b => b.ItemId, b => b.Qty);
                List<KitchenStockLine> take = [.. missing
                    .Select(i => new KitchenStockLine(i.ItemId, Math.Round(Math.Min(i.Need, balances.GetValueOrDefault(i.ItemId)), 3)))
                    .Where(t => t.Qty > 0)];
                if (take.Count > 0)
                {
                    Result<KitchenPostedDoc> moved = await stock.PostTransferInAsync(
                        db, line.WarehouseId!.Value, store.WarehouseId, take, new KitchenDocRef(line.Id, ApprovalRefType, line.Id, line.Number), ct);
                    if (moved.IsFailure)
                    {
                        return moved.Error;
                    }

                    foreach (KitchenPostedLine posted in moved.Value!.Lines)
                    {
                        Result<LineMaterialMovement> movement = LineMaterialMovement.Create(
                            line.Id, posted.ItemId, LineMaterialKind.Received, posted.Qty, posted.Qty * posted.Rate, moved.Value.DocumentId,
                            moved.Value.Number, ApprovalRefType, line.Id, now);
                        if (movement.IsFailure)
                        {
                            return movement.Error;
                        }

                        db.LineMaterialMovements.Add(movement.Value!);
                    }

                    await db.SaveChangesAsync(ct);
                }
            }
        }

        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, ct);
        if (line.Status == ProductionLineStatus.Ready)
        {
            line.SetEstReadyDate(today);
        }

        await db.SaveChangesAsync(ct);
        Result<LineSupplyPlan> plan = await SupplyPlanner.BuildAsync(db, stock, purchaseOrders, line, ct);
        return plan.IsFailure
            ? plan.Error
            : plan.Value! with { Items = [.. plan.Value!.Items.Select(i => CostVisibility.Redact(i, CostVisibility.Visible(currentUser)))] };
    }
}
