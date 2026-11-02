using BuildingBlocks.Persistence;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Stock;

namespace Kitchen.Infrastructure;

/// <summary>
/// K6. Mirrors <c>Inventory.Infrastructure.StockTransactionWriter</c>'s own shape - stages a
/// <see cref="KitchenStockTransaction"/> row onto the change tracker without calling
/// <c>SaveChangesAsync</c> itself, so a caller writing several lines can batch them into the one
/// final save alongside the parent document's own state change.
/// <para>
/// <b>AMS0002-exempt, per-method</b> - the same reasoning as <c>KitchenStockEngine</c>'s own
/// pragmas: the caller already scope-checked the kitchen this transaction belongs to.
/// </para>
/// </summary>
internal static class KitchenLedgerWriter
{
#pragma warning disable AMS0002 // engine primitive - the caller already scope-checked this kitchen; see class doc comment
    public static KitchenStockTransaction Record(
        KitchenDbContext db, Guid kitchenId, Guid productId, Guid sourceBatchId, Guid warehouseId, decimal signedQuantity,
        KitchenStockTransactionType transactionType, DateTime transactionDate, string sourceDocumentType, Guid sourceDocumentId, Guid employeeId)
    {
        KitchenStockTransaction transaction = KitchenStockTransaction.Record(
            kitchenId, productId, sourceBatchId, warehouseId, signedQuantity, transactionType, transactionDate,
            sourceDocumentType, sourceDocumentId, employeeId).ValueOrThrow();

        db.KitchenStockTransactions.Add(transaction);
        return transaction;
    }
#pragma warning restore AMS0002
}
