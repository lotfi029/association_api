using Inventory.Domain.Batches;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>ADR-INV-003: one implicit, never-expiring batch per untracked product, created on
/// first receipt. One stock shape, no query anywhere in this module branches on
/// <c>IsBatchTracked</c> - a non-batch-tracked product's stock still keys by
/// <c>(ProductId, WarehouseId, BatchId)</c> like every other product, just always against this
/// one batch.</summary>
internal static class BatchResolver
{
    public static async Task<ProductBatch> GetOrCreateImplicitBatchAsync(InventoryDbContext db, Guid productId, CancellationToken ct)
    {
        ProductBatch? existing = await db.ProductBatches
            .FirstOrDefaultAsync(b => b.ProductId == productId && b.BatchNumber == ProductBatch.UntrackedBatchNumber && b.IsActive, ct);

        if (existing is not null)
        {
            return existing;
        }

        var batch = ProductBatch.Create(
            productId, ProductBatch.UntrackedBatchNumber, expiryDate: null, productionDate: null, supplierId: null, sourceReceiptId: null, unitValue: null);

        db.ProductBatches.Add(batch);
        await db.SaveChangesAsync(ct);
        return batch;
    }
}
