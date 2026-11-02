using BuildingBlocks.Persistence;
using Inventory.Domain.Enums;
using Inventory.Domain.Stock;

namespace Inventory.Infrastructure;

/// <summary>
/// Stages a <see cref="StockTransaction"/> row onto the change tracker - does not call
/// <c>SaveChangesAsync</c> itself, so a caller writing several lines (a receipt's items, say) can
/// batch them into the one final <c>SaveChangesAsync</c> that also persists the parent document's
/// own state change, all inside the same ambient transaction
/// (<c>DomainEventDispatchDecorator</c>). <see cref="StockEngine"/>'s own decrement/increment
/// calls run immediately (they need a real conditional check now); this class's inserts do not,
/// so there is nothing to gain from calling <c>SaveChangesAsync</c> here too. Same non-handler,
/// previously-invisible-to-AMS0002-condition-(a) shape as <see cref="StockEngine"/> - see that
/// class's own doc comment for why that is correct, not a gap.
/// <para>
/// <b>AMS0002-exempt (FIX-5/INV-FIX-0):</b> FIX-5 widened condition (a) past the handler-class
/// boundary, so both methods' <c>DbSet&lt;StockTransaction&gt;</c> access is now visible.
/// Suppressed per-method for the identical reason as <see cref="StockEngine"/>: the
/// (productId, warehouseId, batchId) triple was already scope-checked by the caller before
/// either method ran.
/// </para>
/// </summary>
internal static class StockTransactionWriter
{
#pragma warning disable AMS0002 // engine primitive - the caller already scope-checked this warehouse; see class doc comment
    public static StockTransaction Record(
        InventoryDbContext db, Guid productId, Guid warehouseId, Guid batchId, decimal signedQuantity,
        StockTransactionType transactionType, DateTime transactionDate, string sourceDocumentType, Guid sourceDocumentId, Guid employeeId)
    {
        StockTransaction transaction = StockTransaction.Record(
            productId, warehouseId, batchId, signedQuantity, transactionType, transactionDate,
            sourceDocumentType, sourceDocumentId, employeeId).ValueOrThrow();

        db.StockTransactions.Add(transaction);
        return transaction;
    }
#pragma warning restore AMS0002

    /// <summary>N6's cancellation shape: a new, opposite-signed transaction referencing the one
    /// it reverses - <see cref="StockTransaction"/> is insert-only (FR-TRX-003), so a mistaken or
    /// cancelled movement is never edited or deleted, only offset by a second row.</summary>
#pragma warning disable AMS0002 // engine primitive - the caller already scope-checked this warehouse; see class doc comment
    public static StockTransaction Reverse(InventoryDbContext db, StockTransaction original, DateTime reversalDate, Guid employeeId)
    {
        StockTransaction reversal = StockTransaction.Record(
            original.ProductId, original.WarehouseId, original.BatchId, -original.Quantity, StockTransactionType.Reversal,
            reversalDate, original.SourceDocumentType, original.SourceDocumentId, employeeId, original.Id).ValueOrThrow();

        db.StockTransactions.Add(reversal);
        return reversal;
    }
#pragma warning restore AMS0002
}
