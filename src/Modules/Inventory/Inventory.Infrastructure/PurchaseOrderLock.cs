using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>KLF (review M4): every write to a Draft purchase order takes its row <c>FOR UPDATE</c> before the first tracked read,
/// so an edit can't land after the order was sent for approval or sent by finance (the send takes the same lock). A missing
/// order locks nothing; the caller's own read then answers 404.</summary>
internal static class PurchaseOrderLock
{
    public static Task LockAsync(InventoryDbContext db, Guid purchaseOrderId, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"PurchaseOrders\" WHERE \"Id\" = {purchaseOrderId} FOR UPDATE").ToListAsync(ct);

    /// <summary>The order of a line, read untracked, then locked. Null when the line doesn't exist.</summary>
    public static async Task<Guid?> LockForLineAsync(InventoryDbContext db, Guid lineId, CancellationToken ct)
    {
        Guid? orderId = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.Id == lineId).Select(l => (Guid?)l.PurchaseOrderId).FirstOrDefaultAsync(ct);
        if (orderId is { } id)
        {
            await LockAsync(db, id, ct);
        }

        return orderId;
    }
}
