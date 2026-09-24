using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>
/// Design doc §7, plan §2.4. The only writer of <c>inv.Stock</c> - every handler that moves stock
/// (N6 receiving, N7 distribution, N8 transfers/adjustments/returns) goes through this, never
/// touching the table directly. Deliberately a plain static class, not a CQRS handler - reads
/// <c>DbSet&lt;Stock&gt;</c> unscoped by design (see this class's own second paragraph) and is
/// therefore invisible to AMS0002 condition (a) on this branch (a non-handler class; matches
/// <c>AccessRails.cs</c>'s own pre-widening shape in Hr) - not a suppression, since the analyzer
/// never inspects it at all.
/// <para>
/// <b>Unscoped is correct here, not a gap.</b> By the time a caller reaches this engine it has
/// already resolved a specific <c>(productId, warehouseId, batchId)</c> triple through its own
/// warehouse-scoped read/write path (<c>ApplyWarehouseScope</c>/<c>EnsureWarehouseInScopeAsync</c>
/// upstream, in the handler) - the engine's job is applying a decrement/increment to a triple the
/// caller has already proven it may act on, exactly the same relationship HR's <c>ScopeGuard</c>
/// has to a handler's own second, unscoped tracked fetch.
/// </para>
/// <para>
/// <b>AMS0002-exempt (FIX-5/INV-FIX-0):</b> FIX-5 widened condition (a) past the handler-class
/// boundary, so <see cref="TryDecrementAsync"/>'s own <c>DbSet&lt;Stock&gt;</c> read is now
/// visible to the analyzer. Suppressed per-method, with this reasoning recorded in
/// <c>CLAUDE.md</c>'s closed non-handler-helper list (same shape as <c>AccessRails.cs</c>'s own
/// per-method pragmas in Hr): the warehouse the triple belongs to was already scope-checked by
/// the caller, one call frame up, exactly as this class's own second paragraph above says.
/// </para>
/// </summary>
internal static class StockEngine
{
    /// <summary>Design doc §7's own statement, ported verbatim in shape: a single conditional
    /// <c>UPDATE</c> inside the caller's own transaction. Zero rows affected means insufficient
    /// stock - the caller's own transaction rolls back (or the caller returns
    /// <c>Result.Failure</c> before writing anything else) rather than this method throwing.
    /// Backstop 2 of 3 (backstop 1 is the caller's own validating read before calling this;
    /// backstop 3 is <c>CHECK (quantity &gt;= 0)</c> on the table itself, N1's own
    /// migration).</summary>
#pragma warning disable AMS0002 // engine primitive - the caller already scope-checked this warehouse; see class doc comment
    public static async Task<bool> TryDecrementAsync(
        InventoryDbContext db, Guid productId, Guid warehouseId, Guid batchId, decimal quantity, CancellationToken ct)
    {
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Decrement quantity must be positive.");
        }

        int rows = await db.Stock
            .Where(s => s.ProductId == productId && s.WarehouseId == warehouseId && s.BatchId == batchId && s.Quantity >= quantity)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Quantity, x => x.Quantity - quantity), ct);

        return rows > 0;
    }
#pragma warning restore AMS0002

    /// <summary>Plan §2.4: <c>INSERT ... ON CONFLICT (...) DO UPDATE</c> - strictly safer than
    /// SQL Server's <c>MERGE</c> (the source's own mechanism), atomic against a concurrent
    /// increment of the same key with no read-then-write race. Raw SQL - EF Core has no
    /// first-class upsert API, and the column names are PascalCase, matching this module's own
    /// established convention (N1: Hr's real columns are PascalCase too, not the plan's
    /// illustrative snake_case).</summary>
    public static async Task IncrementAsync(
        InventoryDbContext db, Guid productId, Guid warehouseId, Guid batchId, decimal quantity, CancellationToken ct)
    {
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Increment quantity must be positive.");
        }

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO inv."Stock" ("ProductId", "WarehouseId", "BatchId", "Quantity")
            VALUES ({productId}, {warehouseId}, {batchId}, {quantity})
            ON CONFLICT ("ProductId", "WarehouseId", "BatchId")
            DO UPDATE SET "Quantity" = inv."Stock"."Quantity" + EXCLUDED."Quantity"
            """,
            ct);
    }

    /// <summary>INV-FIX-1/B5. An atomic compare-and-set for confirming a physical count: applies
    /// <paramref name="countedQuantity"/> only if the row's current quantity still equals
    /// <paramref name="expectedQuantity"/> (the snapshot the count was taken against) - the same
    /// single-conditional-statement shape as <see cref="TryDecrementAsync"/>, generalized from "at
    /// least X" to "exactly X," so a caller never re-bases a stale count onto whatever the row
    /// happens to hold now. A row is never deleted anywhere in this module (only ever created once
    /// and its quantity changed thereafter), so "no row yet" is indistinguishable from
    /// "<paramref name="expectedQuantity"/> was captured as the implicit zero of a
    /// never-before-seen triple" - handled by the raw upsert below, itself guarded by the SAME
    /// no-conflict condition, so a row that WAS created by someone else since the count was taken
    /// correctly falls through to "false," not a silent insert.</summary>
#pragma warning disable AMS0002 // engine primitive - the caller already scope-checked this warehouse; see class doc comment
    public static async Task<bool> TryApplyCountAsync(
        InventoryDbContext db, Guid productId, Guid warehouseId, Guid batchId, decimal expectedQuantity, decimal countedQuantity, CancellationToken ct)
    {
        if (countedQuantity < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(countedQuantity), "Counted quantity cannot be negative.");
        }

        int rows = await db.Stock
            .Where(s => s.ProductId == productId && s.WarehouseId == warehouseId && s.BatchId == batchId && s.Quantity == expectedQuantity)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Quantity, countedQuantity), ct);

        if (rows > 0)
        {
            return true;
        }

        if (expectedQuantity != 0)
        {
            // A real row exists (or existed) with a different quantity than expected - stale,
            // never a "no row" case. Fail, do not fall through to the insert below.
            return false;
        }

        // expectedQuantity was 0: either the row genuinely does not exist yet (a real "no row"
        // case - insert it), or it now exists with a non-zero quantity that moved away from the
        // captured zero (stale, same as above) - ON CONFLICT DO NOTHING makes the insert a no-op
        // in that second case, so 0 rows affected there means the same "stock changed" outcome.
        int insertedRows = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO inv."Stock" ("ProductId", "WarehouseId", "BatchId", "Quantity")
            VALUES ({productId}, {warehouseId}, {batchId}, {countedQuantity})
            ON CONFLICT ("ProductId", "WarehouseId", "BatchId") DO NOTHING
            """,
            ct);

        return insertedRows > 0;
    }
#pragma warning restore AMS0002
}
