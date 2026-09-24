using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure;

/// <summary>
/// K8. Mirrors <c>KitchenStockEngine</c>'s own shape - the only writer of
/// <c>MealBatch.RemainingQty</c> (<see cref="Domain.Meals.MealBatch.ReduceRemaining"/> is the
/// in-memory reconciliation setter for AFTER a successful conditional decrement here, never the
/// guard itself, per that method's own doc comment). No upsert counterpart - a <c>MealBatch</c> row
/// is created exactly once, by K7's own Produce, never re-inserted.
/// <para>
/// <b>AMS0002-exempt, per-method</b> - the same reasoning as <c>KitchenStockEngine</c>'s own
/// pragmas: the caller already scope-checked the kitchen this batch belongs to (or, for
/// <c>MealExpiryWriteOffJob</c>, is a system-wide background job with no caller to scope by at
/// all, the identical shape <c>LowStockJob</c> already has in Inventory).
/// </para>
/// </summary>
internal static class MealStockEngine
{
#pragma warning disable AMS0002 // engine primitive - the caller already scope-checked this kitchen (or is system-wide background work); see class doc comment
    public static async Task<bool> TryDecrementAsync(KitchenDbContext db, Guid mealBatchId, decimal quantity, CancellationToken ct)
    {
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Decrement quantity must be positive.");
        }

        int rows = await db.MealBatches
            .Where(b => b.Id == mealBatchId && b.RemainingQty >= quantity)
            .ExecuteUpdateAsync(b => b.SetProperty(x => x.RemainingQty, x => x.RemainingQty - quantity), ct);

        return rows > 0;
    }
#pragma warning restore AMS0002
}
