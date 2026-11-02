using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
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

    public static Result<KitchenStockTransaction> Record(
        Guid kitchenId, Guid productId, Guid sourceBatchId, Guid warehouseId, decimal quantity,
        KitchenStockTransactionType transactionType, DateTime transactionDate, string sourceDocumentType,
        Guid sourceDocumentId, Guid employeeId, Guid? reversalOfTransactionId = null)
    {
        if (kitchenId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (productId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (sourceBatchId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (quantity == 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (DomainErrors.Blank(sourceDocumentType))
        {
            return DomainErrors.ValueRequired;
        }

        if (sourceDocumentId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (employeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new KitchenStockTransaction(
            kitchenId, productId, sourceBatchId, warehouseId, quantity, transactionType, transactionDate,
            sourceDocumentType, sourceDocumentId, reversalOfTransactionId, employeeId);
    }
}
