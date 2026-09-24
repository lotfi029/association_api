using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure;

/// <summary>
/// K6. Mirrors <c>Inventory.Infrastructure.StockEngine</c>'s own shape exactly - the only writer of
/// <c>kit."KitchenStock"</c>. A plain static class, not a CQRS handler; by the time a caller
/// reaches this engine it has already resolved a specific <c>(kitchenId, productId, sourceBatchId,
/// warehouseId)</c> quadruple through its own kitchen-scoped path
/// (<c>ApplyKitchenScope</c>/<c>EnsureKitchenWritableAsync</c> upstream, in the handler) - the
/// engine's job is applying an increment/decrement to a key the caller has already proven it may
/// act on, the same relationship <c>StockEngine</c> has to Inventory's own callers.
/// <para>
/// <b>AMS0002-exempt, per-method</b> - the same reasoning as <c>StockEngine</c>'s own pragmas.
/// Kitchen's non-handler-helper AMS0002 list gains its 4th class here.
/// </para>
/// </summary>
internal static class KitchenStockEngine
{
    /// <summary>A single conditional <c>UPDATE</c> inside the caller's own transaction - zero rows
    /// affected means insufficient stock, and the caller returns <c>Result.Failure</c> without
    /// writing anything else, rather than this method throwing.</summary>
#pragma warning disable AMS0002 // engine primitive - the caller already scope-checked this kitchen; see class doc comment
    public static async Task<bool> TryDecrementAsync(
        KitchenDbContext db, Guid kitchenId, Guid productId, Guid sourceBatchId, Guid warehouseId, decimal quantity, CancellationToken ct)
    {
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Decrement quantity must be positive.");
        }

        int rows = await db.KitchenStock
            .Where(s => s.KitchenId == kitchenId && s.ProductId == productId && s.SourceBatchId == sourceBatchId
                && s.WarehouseId == warehouseId && s.Quantity >= quantity)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Quantity, x => x.Quantity - quantity), ct);

        return rows > 0;
    }
#pragma warning restore AMS0002

    /// <summary>R6's own upsert: <c>INSERT ... ON CONFLICT (KitchenId, ProductId, SourceBatchId,
    /// WarehouseId) DO UPDATE</c> - atomic against a concurrent increment of the same key, no
    /// read-then-write race. <see cref="Domain.Stock.KitchenStock.FirstReceivedOn"/>,
    /// <c>BatchNumber</c>, <c>ExpiryDate</c> and <c>UnitValue</c> are write-once: the
    /// <c>ON CONFLICT</c> clause touches only <c>Quantity</c>, matching this entity's own doc
    /// comment (they are copied from the immutable <c>SourceBatchId</c> at first receive and never
    /// legitimately differ on a later receive of the same batch).</summary>
#pragma warning disable AMS0002 // engine primitive - the caller already scope-checked this kitchen; see class doc comment
    public static async Task IncrementAsync(
        KitchenDbContext db, Guid kitchenId, Guid productId, Guid sourceBatchId, Guid warehouseId,
        string? batchNumber, DateOnly? expiryDate, decimal? unitValue, decimal quantity, DateOnly firstReceivedOn, CancellationToken ct)
    {
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Increment quantity must be positive.");
        }

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO kit."KitchenStock" ("KitchenId", "ProductId", "SourceBatchId", "WarehouseId", "BatchNumber", "ExpiryDate", "UnitValue", "Quantity", "FirstReceivedOn")
            VALUES ({kitchenId}, {productId}, {sourceBatchId}, {warehouseId}, {batchNumber}, {expiryDate}, {unitValue}, {quantity}, {firstReceivedOn})
            ON CONFLICT ("KitchenId", "ProductId", "SourceBatchId", "WarehouseId")
            DO UPDATE SET "Quantity" = kit."KitchenStock"."Quantity" + EXCLUDED."Quantity"
            """,
            ct);
    }
#pragma warning restore AMS0002
}
