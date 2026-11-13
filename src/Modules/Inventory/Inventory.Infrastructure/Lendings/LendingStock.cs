using Inventory.Domain.Stock;
using Inventory.Infrastructure.Stock;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Infrastructure.Lendings;

/// <summary>
/// INV3 (plan P3 rewire, D17/D18): every lending step that moves a unit in or out of a warehouse posts ONE stock move of
/// ±1 through <see cref="StockPoster"/> - hand-over (6, out at the moving-average rate), return (7, in at the current rate),
/// retirement of an in-warehouse unit (8, out) and «عُثر عليه» (9, in). The line id is the lending line / unit the move is
/// for, so the ledger names it. Callers already passed the lending's (or unit's) warehouse write gate.
/// </summary>
internal static class LendingStock
{
    public static async Task<Result> MoveAsync(
        InventoryDbContext db, VoucherType type, Guid voucherId, string voucherNo, DateOnly postingDate, Guid? employeeId,
        Guid itemId, Guid warehouseId, decimal qty, Guid? lineId, DateTime nowUtc, CancellationToken ct)
    {
        Result<IReadOnlyList<PostedMove>> posted = await StockPoster.PostAsync(
            db, new StockVoucher(type, voucherId, voucherNo, postingDate, employeeId),
            [new StockMove(itemId, warehouseId, qty, null, lineId)], nowUtc, ct);
        return posted.IsFailure ? Result.Failure(posted.Error) : Result.Success();
    }

    /// <summary>LR-FIX-2 / D16: the item rows FOR SHARE (ordered), true when any is lendable - the lendable toggle takes FOR
    /// UPDATE and checks for units and ledger rows, so a lending step and a toggle never interleave.</summary>
    public static async Task<bool> AnyLendableAsync(InventoryDbContext db, IReadOnlyCollection<Guid> itemIds, CancellationToken ct)
    {
        Guid[] ids = [.. itemIds.Distinct().Order()];
        List<bool> flags = await db.Database.SqlQuery<bool>(
            $"SELECT \"IsLendable\" AS \"Value\" FROM inv.\"Items\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR SHARE").ToListAsync(ct);
        return flags.Contains(true);
    }

    /// <summary>The item row FOR SHARE (or FOR UPDATE) - a unit registration or an opening loan holds it so the lendable flag
    /// can't change under it. Empty when the item doesn't exist.</summary>
    public static Task<List<Guid>> LockItemAsync(InventoryDbContext db, Guid itemId, bool exclusive, CancellationToken ct) =>
        exclusive
            ? db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"Items\" WHERE \"Id\" = {itemId} FOR UPDATE").ToListAsync(ct)
            : db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"Items\" WHERE \"Id\" = {itemId} FOR SHARE").ToListAsync(ct);
}
