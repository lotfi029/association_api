using Inventory.Contracts.Kitchen;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure.Lines;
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

    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>KLF (H2): one run at a time - the boot step and <c>POST …/store-retirement/run</c> share it.</summary>
    public static async Task<Result> RunAsync(IServiceProvider services, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            (Result result, bool attempted) = await RunOnceAsync(services, ct);
            if (attempted)
            {
                await RecordAsync(services, result, ct);
            }

            return result;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// KLF-2 (H2): the attempt is stored on the production settings row, in its own scope (the run's transaction is already
    /// rolled back on a failure), so the settings page still shows the reason after a restart. Only a real attempt (the store
    /// was active) is stored - a boot with nothing to retire writes nothing.
    /// </summary>
    private static async Task RecordAsync(IServiceProvider services, Result result, CancellationToken ct)
    {
        await using AsyncServiceScope scope = services.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
        KitchenDbContext db = scope.ServiceProvider.GetRequiredService<KitchenDbContext>();
        TimeProvider clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        Domain.Settings.ProductionSetting? row = await db.ProductionSettings
            .FirstOrDefaultAsync(s => s.Id == Domain.Settings.ProductionSetting.SingletonId, ct);
        if (row is null)
        {
            row = Domain.Settings.ProductionSetting.New();
            db.ProductionSettings.Add(row);
        }

        row.RecordStoreRetirement(clock.GetUtcNow().UtcDateTime, result.IsFailure ? result.Error : null);
        await db.SaveChangesAsync(ct);
    }

#pragma warning disable AMS0002 // system-authored boot step over every line of the one hidden store - no caller to scope
    private static async Task<(Result Result, bool Attempted)> RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        // Its own async scope: the kitchen stock contract is IAsyncDisposable only, which the host's sync seed scope can't dispose.
        await using AsyncServiceScope scope = services.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
        KitchenDbContext db = scope.ServiceProvider.GetRequiredService<KitchenDbContext>();
        IKitchenStockPosting stock = scope.ServiceProvider.GetRequiredService<IKitchenStockPosting>();
        ILogger logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(KitchenStoreRetirement));

        KitchenStoreInfo? store = await stock.GetStoreAsync(ct);
        if (store is not { IsActive: true })
        {
            return (Result.Success(), false);
        }

        Result<Guid> target = await KitchenStore.ResolveAsync(db, ct);
        if (target.IsFailure)
        {
            logger.LogWarning("Kitchen store retirement skipped: no default kitchen warehouse is set.");
            return (target.Error, true);
        }

        // KLF (H1): stock never moves into an inactive warehouse - the default must be active, and a line whose own warehouse
        // is inactive sends what it keeps to the default instead.
        HashSet<Guid> active = [.. (await scope.ServiceProvider.GetRequiredService<Inventory.Contracts.IWarehouseDirectory>().GetAllAsync("All", ct))
            .Where(w => w.IsActive).Select(w => w.Id)];
        Guid defaultWarehouse = target.Value;
        if (!active.Contains(defaultWarehouse))
        {
            logger.LogWarning("Kitchen store retirement skipped: the default kitchen warehouse is inactive.");
            return (SupplyErrors.DefaultInactive, true);
        }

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
            .Select(g => (WarehouseId: active.Contains(g.Key.WarehouseId) ? g.Key.WarehouseId : defaultWarehouse, g.Key.ItemId,
                Qty: Math.Max(0, g.Sum(r => LineMaterialMovement.SignOf(r.Kind) * r.Qty))))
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
                return (moved.Error, true);
            }
        }

        Result<int> retired = await stock.RetireStoreAsync(db, store.WarehouseId, defaultWarehouse, ct);
        if (retired.IsFailure)
        {
            logger.LogWarning("Kitchen store retirement stopped: {Code}.", retired.Error.Code);
            return (retired.Error, true);
        }

        await tx.CommitAsync(ct);
        logger.LogInformation(
            "Kitchen store retired: stock moved to {Warehouses} warehouse(s), {Orders} open purchase order(s) moved, store deactivated.",
            moves.Count, retired.Value);

        // KLF (H3): materials a closed line still keeps stay with it until someone returns them by hand.
        int closedHolding = await LineLeftovers.CountAsync(db, ct);
        if (closedHolding > 0)
        {
            logger.LogInformation("{Lines} closed production line(s) still keep materials; return them from the leftovers list.", closedHolding);
        }

        return (Result.Success(), true);
    }
#pragma warning restore AMS0002
}
