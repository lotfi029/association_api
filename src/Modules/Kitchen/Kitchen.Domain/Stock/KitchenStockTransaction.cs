using Kitchen.Domain.Enums;
using SharedKernel;

namespace Kitchen.Domain.Stock;

/// <summary>
/// Mirrors <c>Inventory.Domain.Stock.StockTransaction</c>'s own shape exactly - the raw-material
/// insert-only ledger for a kitchen's own stock. <see cref="Entity"/> only, not
/// <c>IAuditable</c>, no <c>Update</c>. Database-enforced immutability (REVOKE + row trigger +
/// statement-level no-truncate trigger) is K1's own migration, matching Inventory's own
/// INV-FIX-5/M11 precedent from the start rather than adding the statement-level trigger later.
/// </summary>
internal sealed class KitchenStockTransaction : Entity
{
    private KitchenStockTransaction()
    {
    }

    private KitchenStockTransaction(
        Guid kitchenId, Guid productId, Guid sourceBatchId, Guid warehouseId, decimal quantity,
        KitchenStockTransactionType transactionType, DateTime transactionDate, string sourceDocumentType,
        Guid sourceDocumentId, Guid? reversalOfTransactionId, Guid employeeId)
    {
        KitchenId = kitchenId;
        ProductId = productId;
        SourceBatchId = sourceBatchId;
        WarehouseId = warehouseId;
        Quantity = quantity;
        TransactionType = transactionType;
        TransactionDate = transactionDate;
        SourceDocumentType = sourceDocumentType;
        SourceDocumentId = sourceDocumentId;
        ReversalOfTransactionId = reversalOfTransactionId;
        EmployeeId = employeeId;
    }

    public Guid KitchenId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid SourceBatchId { get; private set; }
    public Guid WarehouseId { get; private set; }

    /// <summary>Signed - positive for an increase, negative for a decrease.</summary>
    public decimal Quantity { get; private set; }

    public KitchenStockTransactionType TransactionType { get; private set; }
    public DateTime TransactionDate { get; private set; }
    public string SourceDocumentType { get; private set; } = null!;
    public Guid SourceDocumentId { get; private set; }
    public Guid? ReversalOfTransactionId { get; private set; }
    public Guid EmployeeId { get; private set; }

    public static KitchenStockTransaction Record(
        Guid kitchenId, Guid productId, Guid sourceBatchId, Guid warehouseId, decimal quantity,
        KitchenStockTransactionType transactionType, DateTime transactionDate, string sourceDocumentType,
        Guid sourceDocumentId, Guid employeeId, Guid? reversalOfTransactionId = null)
    {
        if (kitchenId == Guid.Empty)
        {
            throw new ArgumentException("Kitchen id is required.", nameof(kitchenId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (sourceBatchId == Guid.Empty)
        {
            throw new ArgumentException("Source batch id is required.", nameof(sourceBatchId));
        }

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        if (quantity == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "A stock transaction cannot move zero quantity.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDocumentType);

        if (sourceDocumentId == Guid.Empty)
        {
            throw new ArgumentException("Source document id is required.", nameof(sourceDocumentId));
        }

        if (employeeId == Guid.Empty)
        {
            throw new ArgumentException("Employee id is required.", nameof(employeeId));
        }

        return new KitchenStockTransaction(
            kitchenId, productId, sourceBatchId, warehouseId, quantity, transactionType, transactionDate,
            sourceDocumentType, sourceDocumentId, reversalOfTransactionId, employeeId);
    }
}
