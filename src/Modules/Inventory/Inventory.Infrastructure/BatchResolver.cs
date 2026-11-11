using BuildingBlocks.Persistence;
using Inventory.Domain.Batches;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Inventory.Infrastructure;

/// <summary>ADR-INV-003: one implicit, never-expiring batch per untracked product, created on
/// first receipt. One stock shape, no query anywhere in this module branches on
/// <c>IsBatchTracked</c> - a non-batch-tracked product's stock still keys by
/// <c>(ProductId, WarehouseId, BatchId)</c> like every other product, just always against this
/// one batch.
/// <para>
/// <b>INV-FIX-2/D1: keyed on (ProductId, SupplierId, UnitValue), not ProductId alone.</b> Before
/// this, every untracked product had exactly ONE implicit batch regardless of who supplied it or
/// what it was worth - §2.7's own supplier filter (<c>ApplySupplierFilter</c>, joined through
/// <c>ProductBatch.SupplierId</c>) silently dropped every untracked product, since the one batch's
/// <c>SupplierId</c> was always whichever donor happened to receipt first, and the aid-value
/// report could never value what it couldn't attribute. Now a distinct implicit batch per
/// (product, supplier, unit value) triple - two donors giving the same untracked product get two
/// separate implicit batches, each correctly attributable and valuable. <c>BatchNumber</c> stays
/// the literal <c>"(none)"</c> for every one of them (owner decision D1).
/// </para>
/// </summary>
internal static class BatchResolver
{
    /// <summary>UOM: the implicit batch is keyed (product, supplier, unit value, unit) - the same untracked product received
    /// in two units is two batches, so two balances.</summary>
    public static async Task<ProductBatch> GetOrCreateImplicitBatchAsync(
        InventoryDbContext db, Guid productId, Guid? supplierId, decimal? unitValue, Guid unitOfMeasureId, CancellationToken ct)
    {
        ProductBatch? existing = await FindImplicitBatchAsync(db, productId, supplierId, unitValue, unitOfMeasureId, ct);
        if (existing is not null)
        {
            return existing;
        }

        ProductBatch batch = ProductBatch.Create(
            productId, ProductBatch.UntrackedBatchNumber, expiryDate: null, productionDate: null, supplierId, sourceReceiptId: null, unitValue, unitOfMeasureId).ValueOrThrow();

        db.ProductBatches.Add(batch);

        // INV-FIX-2/D1: two concurrent first-receipts of the identical (product, supplier, unit
        // value) triple can both miss the existence check above and both try to insert - a real,
        // legitimate race (two donors' receipts confirmed at the same moment), not a bug. A
        // savepoint around just this insert lets the retry below run even when this is the very
        // first SaveChangesAsync in the caller's own ambient transaction (DomainEventDispatchDecorator's
        // own BeginTransactionAsync) - EF Core's automatic per-SaveChanges savepoint only covers
        // the SECOND and later calls in a transaction, never the first, and this can legitimately
        // be the first (e.g. a receipt's very first line is an untracked product).
        IDbContextTransaction? transaction = db.Database.CurrentTransaction;
        if (transaction is not null)
        {
            await transaction.CreateSavepointAsync("implicit_batch_insert", ct);
        }

        try
        {
            await db.SaveChangesAsync(ct);
            return batch;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" })
        {
            if (transaction is not null)
            {
                await transaction.RollbackToSavepointAsync("implicit_batch_insert", ct);
            }

            db.Entry(batch).State = EntityState.Detached;

            ProductBatch? retried = await FindImplicitBatchAsync(db, productId, supplierId, unitValue, unitOfMeasureId, ct);
            if (retried is null)
            {
                throw;
            }

            return retried;
        }
    }

    private static Task<ProductBatch?> FindImplicitBatchAsync(
        InventoryDbContext db, Guid productId, Guid? supplierId, decimal? unitValue, Guid unitOfMeasureId, CancellationToken ct) =>
        db.ProductBatches.FirstOrDefaultAsync(
            b => b.ProductId == productId && b.BatchNumber == ProductBatch.UntrackedBatchNumber
                && b.SupplierId == supplierId && b.UnitValue == unitValue && b.UnitOfMeasureId == unitOfMeasureId && b.IsActive,
            ct);
}
