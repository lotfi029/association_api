using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Lines;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// PWK D6, one place: after the kitchen store's free extra was given (<see cref="LineReadiness.AllocateAsync"/>), what a line still
/// needs is taken at once from the line's own warehouse (as much as it holds) by one transfer into the store, recorded as
/// <c>Received</c> movements of the line. Used by the line approval and by an extra approved on an open line. The caller holds the
/// readiness lock and has saved its own changes (the allocation reads them back).
/// </summary>
internal static class LineWarehouseTake
{
    public static async Task<Result> TakeMissingAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ProductionLine line, Guid storeId,
        string refType, Guid refId, DateTime now, CancellationToken ct)
    {
        if (line.WarehouseId is not { } warehouseId || warehouseId == storeId)
        {
            return Result.Success();
        }

        Dictionary<Guid, LineSupplyState> states = await LineReadiness.AllocateAsync(db, stock, purchaseOrders, storeId, null, ct);
        if (!states.TryGetValue(line.Id, out LineSupplyState? state))
        {
            return Result.Success();
        }

        List<LineItemSupply> missing = [.. state.Items.Where(i => i.Need > 0)];
        if (missing.Count == 0)
        {
            return Result.Success();
        }

        var balances = (await stock.GetWarehouseBalancesAsync([.. missing.Select(i => i.ItemId)], ct))
            .Where(b => b.WarehouseId == warehouseId).ToDictionary(b => b.ItemId, b => b.Qty);
        List<KitchenStockLine> take = [.. missing
            .Select(i => new KitchenStockLine(i.ItemId, Math.Round(Math.Min(i.Need, balances.GetValueOrDefault(i.ItemId)), 3)))
            .Where(t => t.Qty > 0)];
        if (take.Count == 0)
        {
            return Result.Success();
        }

        Result<KitchenPostedDoc> moved = await stock.PostTransferInAsync(
            db, warehouseId, storeId, take, new KitchenDocRef(line.Id, refType, refId, line.Number), ct);
        if (moved.IsFailure)
        {
            return moved.Error;
        }

        foreach (KitchenPostedLine posted in moved.Value!.Lines)
        {
            Result<LineMaterialMovement> movement = LineMaterialMovement.Create(
                line.Id, posted.ItemId, LineMaterialKind.Received, posted.Qty, posted.Qty * posted.Rate, moved.Value.DocumentId,
                moved.Value.Number, refType, refId, now);
            if (movement.IsFailure)
            {
                return movement.Error;
            }

            db.LineMaterialMovements.Add(movement.Value!);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
