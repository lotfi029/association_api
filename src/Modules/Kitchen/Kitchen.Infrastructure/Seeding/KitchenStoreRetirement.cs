using Inventory.Contracts.Kitchen;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure.Stock;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Kitchen.Infrastructure.Seeding;

/// <summary>
/// KL-A6 (Q12, owner decision 2026-12-05): the hidden kitchen store (<c>Warehouses.IsKitchenStore</c>) is retired once, at boot.
/// What a line still keeps there moves to that line's own warehouse; the rest moves to the default kitchen warehouse; its open
/// purchase orders are pointed at the default kitchen warehouse and the store is deactivated - all in one transaction. Runs
/// again (and does nothing) once the store is inactive. A target that requires receiving gets the stock in transit (dispatched,
/// received through Inventory) - a recorded deviation.
/// </summary>
internal static class KitchenStoreRetirement
{
    public const string RefType = "KitchenStoreRetire";

#pragma warning disable AMS0002 // system-authored boot step over every line of the one hidden store - no caller to scope
    public static async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        // Its own async scope: the kitchen stock contract is IAsyncDisposable only, which the host's sync seed scope can't dispose.
        await using AsyncServiceScope scope = services.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
        KitchenDbContext db = scope.ServiceProvider.GetRequiredService<KitchenDbContext>();
        IKitchenStockPosting stock = scope.ServiceProvider.GetRequiredService<IKitchenStockPosting>();
        ILogger logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(KitchenStoreRetirement));

        KitchenStoreInfo? store = await stock.GetStoreAsync(ct);
        if (store is not { IsActive: true })
        {
            return;
        }

        Result<Guid> target = await KitchenStore.ResolveAsync(db, ct);
        if (target.IsFailure)
        {
            logger.LogWarning("Kitchen store retirement skipped: no default kitchen warehouse is set.");
            return;
        }

        Guid defaultWarehouse = target.Value;
        await using Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx = await db.Database.BeginTransactionAsync(ct);

        var left = (await stock.GetStoreBalancesAsync(store.WarehouseId, null, ct))
            .Where(b => b.Qty > 0).ToDictionary(b => b.ItemId, b => b.Qty);

        // What each line keeps (floored at zero per line, the AttributedAsync rule), by the line's own warehouse.
        var rows = await (
                from m in db.LineMaterialMovements
                join l in db.ProductionLines on m.LineId equals l.Id
                where l.WarehouseId != null && l.WarehouseId != defaultWarehouse
                group m by new { m.LineId, l.WarehouseId, m.ItemId, m.Kind } into g
                select new { g.Key.LineId, WarehouseId = g.Key.WarehouseId!.Value, g.Key.ItemId, g.Key.Kind, Qty = g.Sum(m => m.Qty) })
            .AsNoTracking().ToListAsync(ct);
        IOrderedEnumerable<(Guid WarehouseId, Guid ItemId, decimal Qty)> retained = rows.GroupBy(r => (r.LineId, r.WarehouseId, r.ItemId))
            .Select(g => (g.Key.WarehouseId, g.Key.ItemId, Qty: Math.Max(0, g.Sum(r => LineMaterialMovement.SignOf(r.Kind) * r.Qty))))
            .Where(x => x.Qty > 0).OrderBy(x => x.WarehouseId).ThenBy(x => x.ItemId);

        Dictionary<Guid, Dictionary<Guid, decimal>> moves = [];
        foreach ((Guid warehouseId, Guid itemId, decimal qty) in retained)
        {
            decimal take = Math.Min(qty, left.GetValueOrDefault(itemId));
            if (take <= 0)
            {
                continue;
            }

            left[itemId] -= take;
            Dictionary<Guid, decimal> lines = moves.TryGetValue(warehouseId, out Dictionary<Guid, decimal>? m) ? m : moves[warehouseId] = [];
            lines[itemId] = lines.GetValueOrDefault(itemId) + take;
        }

        foreach ((Guid itemId, decimal qty) in left.Where(x => x.Value > 0))
        {
            Dictionary<Guid, decimal> lines = moves.TryGetValue(defaultWarehouse, out Dictionary<Guid, decimal>? m) ? m : moves[defaultWarehouse] = [];
            lines[itemId] = lines.GetValueOrDefault(itemId) + qty;
        }

        foreach ((Guid warehouseId, Dictionary<Guid, decimal> lines) in moves.OrderBy(x => x.Key))
        {
            Result<KitchenPostedDoc> moved = await stock.PostReturnAsync(
                db, store.WarehouseId, warehouseId, [.. lines.Select(x => new KitchenStockLine(x.Key, x.Value))],
                new KitchenDocRef(null, RefType, warehouseId, "نقل مخزن المطبخ"), ct);
            if (moved.IsFailure)
            {
                logger.LogWarning("Kitchen store retirement stopped: moving stock to {Warehouse} failed with {Code}.", warehouseId, moved.Error.Code);
                return;
            }
        }

        Result<int> retired = await stock.RetireStoreAsync(db, store.WarehouseId, defaultWarehouse, ct);
        if (retired.IsFailure)
        {
            logger.LogWarning("Kitchen store retirement stopped: {Code}.", retired.Error.Code);
            return;
        }

        await tx.CommitAsync(ct);
        logger.LogInformation(
            "Kitchen store retired: stock moved to {Warehouses} warehouse(s), {Orders} open purchase order(s) moved, store deactivated.",
            moves.Count, retired.Value);
    }
#pragma warning restore AMS0002
}
