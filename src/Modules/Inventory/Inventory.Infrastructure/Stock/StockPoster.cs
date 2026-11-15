using Inventory.Domain.Errors;
using Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Infrastructure.Stock;

/// <summary>One stock move in the item's stock unit: +qty in, −qty out. <see cref="Rate"/> is the incoming rate of an
/// in-move (null = the current rate, or the last one at zero - an SA plus, a found unit, a lending return), or the rate an
/// out-move is valued at (null = the current rate; set for a return at the original rate). <see cref="TakesOutRate"/>: an
/// in-move valued at the rate the earlier out-move of the same line left at (a one-step transfer).</summary>
internal sealed record StockMove(Guid ItemId, Guid WarehouseId, decimal Qty, decimal? Rate, Guid? LineId, bool TakesOutRate = false);

/// <summary>What wrote the moves: the document or lending step, its number and posting date.</summary>
internal sealed record StockVoucher(VoucherType Type, Guid Id, string No, DateOnly PostingDate, Guid? EmployeeId);

/// <summary>The posted result of one move: the rate it was valued at (per stock unit) and its value difference.</summary>
internal sealed record PostedMove(StockMove Move, decimal ValuationRate, decimal ValueDifference, Guid LedgerId);

/// <summary>
/// INV3 (plan P3, WORKFLOWS §0): the ONE writer of <c>StockBalances</c> and <c>StockLedgerEntries</c>. Runs in the ambient
/// transaction the dispatch decorator opened (a failure Result rolls everything back).
/// <list type="number">
/// <item>Insert any missing balance rows (ON CONFLICT DO NOTHING), then lock every touched (item, warehouse) row FOR UPDATE
/// in (ItemId, WarehouseId) order - every path locks in the same order, so two documents never deadlock.</item>
/// <item>Validate availability for ALL out-moves first (aggregated per key, in move order) - all or nothing: a failure is
/// <c>Stock.Insufficient</c> naming the item, warehouse, available and requested quantities, and nothing is written.</item>
/// <item>Apply each move through <see cref="MovingAverage"/>, insert its ledger row, update the balance.</item>
/// </list>
/// <c>CK_StockBalances_ActualQty</c> (≥ 0) is the last guard of D5.
/// <para><b>AMS0002-exempt (non-handler list, per method):</b> every caller has already passed the warehouse scope / write
/// gate of the document or lending step it posts; the poster reads only the balance rows of the moves it was given.</para>
/// </summary>
internal static class StockPoster
{
#pragma warning disable AMS0002 // the caller passed the warehouse gate of the voucher it posts - see class doc comment
    public static async Task<Result<IReadOnlyList<PostedMove>>> PostAsync(
        InventoryDbContext db, StockVoucher voucher, IReadOnlyList<StockMove> moves, DateTime nowUtc, CancellationToken ct,
        IReadOnlyDictionary<Guid, Guid>? reversalOf = null)
    {
        if (moves.Count == 0)
        {
            return Result.Success<IReadOnlyList<PostedMove>>([]);
        }

        Dictionary<(Guid, Guid), StockBalance> balances = await LockAsync(db, moves.Select(m => (m.ItemId, m.WarehouseId)), nowUtc, ct);

        // 2. availability for every out-move first, per key in move order (an in-move earlier on the same key counts).
        var running = balances.ToDictionary(b => b.Key, b => b.Value.ActualQty);
        foreach (StockMove move in moves)
        {
            (Guid, Guid) key = (move.ItemId, move.WarehouseId);
            if (move.Qty < 0 && running[key] < -move.Qty)
            {
                return Result.Failure<IReadOnlyList<PostedMove>>(await InsufficientAsync(db, move, running[key], ct));
            }

            running[key] += move.Qty;
        }

        // 3. apply.
        List<PostedMove> posted = [];
        Dictionary<Guid, decimal> outRates = [];
        foreach (StockMove move in moves)
        {
            StockBalance balance = balances[(move.ItemId, move.WarehouseId)];
            MovingAverage.State before = balance.Current;
            MovingAverage.State after;
            decimal difference, incoming, rate;
            if (move.Qty >= 0)
            {
                rate = move.TakesOutRate && move.LineId is { } outLine && outRates.TryGetValue(outLine, out decimal left) ? left : move.Rate ?? before.Rate;
                (after, difference) = MovingAverage.In(before, move.Qty, rate);
                incoming = rate;
            }
            else
            {
                Result<(MovingAverage.State After, decimal ValueDifference)> outResult = MovingAverage.Out(before, -move.Qty, move.Rate);
                if (outResult.IsFailure)
                {
                    return Result.Failure<IReadOnlyList<PostedMove>>(await InsufficientAsync(db, move, before.Qty, ct));
                }

                (after, difference) = outResult.Value;
                rate = move.Rate ?? before.Rate;
                incoming = 0;
                if (move.LineId is { } line)
                {
                    // KV2-RV (9): the in-leg carries the value that actually left (the last unit takes the whole remaining
                    // value), as a two-step receive does - never value made or lost by the move.
                    outRates[line] = difference != 0 ? MovingAverage.Round(difference / move.Qty, MovingAverage.RateScale) : rate;
                }
            }

            Guid? reversal = move.LineId is { } lineId && reversalOf is not null && reversalOf.TryGetValue(lineId, out Guid of) ? of : null;
            var row = StockLedgerEntry.Create(
                move.ItemId, move.WarehouseId, voucher.PostingDate, nowUtc, voucher.Type, voucher.Id, voucher.No,
                reversal is null ? move.LineId : null, move.Qty, after, incoming, difference, reversal, voucher.EmployeeId);
            db.StockLedgerEntries.Add(row);
            balance.Apply(after, nowUtc);
            posted.Add(new PostedMove(move, rate, difference, row.Id));
        }

        return Result.Success<IReadOnlyList<PostedMove>>(posted);
    }

    /// <summary>
    /// Reverses every not-yet-reversed ledger row of a voucher with its ORIGINAL rates: an in-row goes back out valued at
    /// its incoming rate's value (the exact value difference), an out-row comes back in at the rate it left at. Availability
    /// is checked first (a receipt whose goods were already issued can't be cancelled - <c>Stock.Insufficient</c>).
    /// </summary>
    public static async Task<Result<IReadOnlyList<PostedMove>>> ReverseAsync(
        InventoryDbContext db, VoucherType type, Guid voucherId, StockVoucher reversalVoucher, DateTime nowUtc, CancellationToken ct)
    {
        List<StockLedgerEntry> rows = await db.StockLedgerEntries
            .Where(e => e.VoucherType == type && e.VoucherId == voucherId && !e.IsReversal
                && !db.StockLedgerEntries.Any(r => r.ReversalOfId == e.Id))
            .OrderBy(e => e.CreatedAtUtc).ThenBy(e => e.Id)
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            return Result.Success<IReadOnlyList<PostedMove>>([]);
        }

        // An out-row (value diff d < 0) comes back in at rate = −d / q; an in-row goes out at its incoming rate.
        List<StockMove> moves = [.. rows.Select(r => new StockMove(
            r.ItemId, r.WarehouseId, -r.ActualQty,
            r.ActualQty < 0 ? MovingAverage.Round(-r.StockValueDifference / -r.ActualQty, MovingAverage.RateScale) : r.IncomingRate,
            r.Id))];
        var reversalOf = rows.ToDictionary(r => r.Id, r => r.Id);
        return await PostAsync(db, reversalVoucher, moves, nowUtc, ct, reversalOf);
    }

    /// <summary>Locks the balance rows of these keys (creating missing ones) FOR UPDATE, in key order - a submit that must
    /// read a stable balance before planning (an adjustment's system quantity) takes the lock first.</summary>
    public static async Task LockKeysAsync(InventoryDbContext db, IEnumerable<(Guid ItemId, Guid WarehouseId)> keys, DateTime nowUtc, CancellationToken ct) =>
        _ = await LockAsync(db, keys, nowUtc, ct);

    /// <summary>The current balance of each (item, warehouse) - read only (no lock), for previews and snapshots.</summary>
    public static async Task<Dictionary<(Guid ItemId, Guid WarehouseId), MovingAverage.State>> ReadAsync(
        InventoryDbContext db, IEnumerable<(Guid ItemId, Guid WarehouseId)> keys, CancellationToken ct)
    {
        List<(Guid ItemId, Guid WarehouseId)> list = [.. keys.Distinct()];
        Guid[] items = [.. list.Select(k => k.ItemId).Distinct()];
        Guid[] warehouses = [.. list.Select(k => k.WarehouseId).Distinct()];
        var rows = await db.StockBalances.AsNoTracking()
            .Where(b => items.Contains(b.ItemId) && warehouses.Contains(b.WarehouseId))
            .Select(b => new { b.ItemId, b.WarehouseId, b.ActualQty, b.StockValue, b.ValuationRate })
            .ToListAsync(ct);
        return list.ToDictionary(k => k, k => rows.FirstOrDefault(r => r.ItemId == k.ItemId && r.WarehouseId == k.WarehouseId) is { } r
            ? new MovingAverage.State(r.ActualQty, r.StockValue, r.ValuationRate)
            : new MovingAverage.State(0, 0, 0));
    }

    private static async Task<Dictionary<(Guid, Guid), StockBalance>> LockAsync(
        InventoryDbContext db, IEnumerable<(Guid ItemId, Guid WarehouseId)> keys, DateTime nowUtc, CancellationToken ct)
    {
        List<(Guid ItemId, Guid WarehouseId)> ordered = [.. keys.Distinct().OrderBy(k => k.ItemId).ThenBy(k => k.WarehouseId)];
        Guid[] items = [.. ordered.Select(k => k.ItemId)];
        Guid[] warehouses = [.. ordered.Select(k => k.WarehouseId)];
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO inv."StockBalances" ("ItemId", "WarehouseId", "ActualQty", "ValuationRate", "StockValue", "UpdatedAtUtc")
            SELECT k.i, k.w, 0, 0, 0, {nowUtc} FROM unnest({items}, {warehouses}) AS k(i, w)
            ORDER BY k.i, k.w
            ON CONFLICT ("ItemId", "WarehouseId") DO NOTHING
            """, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT 1 FROM inv."StockBalances" b JOIN unnest({items}, {warehouses}) AS k(i, w) ON b."ItemId" = k.i AND b."WarehouseId" = k.w
            ORDER BY b."ItemId", b."WarehouseId" FOR UPDATE OF b
            """, ct);

        // Read the locked rows fresh (an earlier tracked instance would be stale - the Kitchen R10 lesson). A row this
        // transaction already changed and has not saved yet (an earlier PostAsync of the same request - e.g. one lending
        // hand-over per unit) is NOT reloaded: it was locked by that call and holds the newest value; a reload would throw its
        // pending change away (INV3 P4: two hand-overs wrote −2 to the ledger but −1 to the balance).
        List<StockBalance> rows = await db.StockBalances
            .Where(b => items.Contains(b.ItemId) && warehouses.Contains(b.WarehouseId))
            .ToListAsync(ct);
        foreach (StockBalance row in rows.Where(r => db.Entry(r).State == EntityState.Unchanged))
        {
            await db.Entry(row).ReloadAsync(ct);
        }

        return ordered.ToDictionary(k => ((Guid, Guid))k, k => rows.First(r => r.ItemId == k.ItemId && r.WarehouseId == k.WarehouseId));
    }

    private static async Task<Error> InsufficientAsync(InventoryDbContext db, StockMove move, decimal available, CancellationToken ct)
    {
        string item = await db.Items.Where(i => i.Id == move.ItemId).Select(i => i.Code + " " + i.NameAr).FirstOrDefaultAsync(ct) ?? "?";
        string warehouse = await db.Warehouses.Where(w => w.Id == move.WarehouseId).Select(w => w.NameAr).FirstOrDefaultAsync(ct) ?? "?";
        return StockErrors.Insufficient(item, warehouse, available, -move.Qty);
    }
#pragma warning restore AMS0002
}
