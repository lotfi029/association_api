using Inventory.Domain.Enums;
using SharedKernel;

namespace Inventory.Domain.Stock;

/// <summary>
/// FR-TRX-001/003. The one insert-only ledger - <see cref="Entity"/> only, deliberately not
/// <c>IAuditable</c> (matching WBF's own shape: no <c>IsDeleted</c>, no <c>xmin</c> concurrency
/// token, no <c>Update</c> method anywhere on this type - nothing ever updates a row once
/// written). <see cref="SourceDocumentType"/>/<see cref="SourceDocumentId"/> is a deliberately
/// unmodeled polymorphic reference (design doc §3) - not a foreign key, since it names one of six
/// different document tables. <see cref="ReversalOfTransactionId"/> self-references a prior
/// transaction being reversed (N6's cancellation shape). <c>MachineName</c> is dropped (plan
/// §2.4) - a thick-client field with no meaning behind an API; the acting employee and the
/// request are already recorded. Database-enforced immutability (REVOKE + trigger) is N2's
/// AMS0002 extension and this session's own migration, not this class.
/// </summary>
internal sealed class StockTransaction : Entity
{
    private StockTransaction()
    {
    }

    private StockTransaction(
        Guid productId, Guid warehouseId, Guid batchId, decimal quantity, StockTransactionType transactionType,
        DateTime transactionDate, string sourceDocumentType, Guid sourceDocumentId, Guid? reversalOfTransactionId,
        Guid employeeId)
    {
        ProductId = productId;
        WarehouseId = warehouseId;
        BatchId = batchId;
        Quantity = quantity;
        TransactionType = transactionType;
        TransactionDate = transactionDate;
        SourceDocumentType = sourceDocumentType;
        SourceDocumentId = sourceDocumentId;
        ReversalOfTransactionId = reversalOfTransactionId;
        EmployeeId = employeeId;
    }

    public Guid ProductId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public Guid BatchId { get; private set; }

    /// <summary>Signed - positive for an increase, negative for a decrease. The one field that
    /// tells apart a receipt line from a distribution line without consulting
    /// <see cref="TransactionType"/>.</summary>
    public decimal Quantity { get; private set; }

    public StockTransactionType TransactionType { get; private set; }
    public DateTime TransactionDate { get; private set; }
    public string SourceDocumentType { get; private set; } = null!;
    public Guid SourceDocumentId { get; private set; }
    public Guid? ReversalOfTransactionId { get; private set; }

    /// <summary>Bare <c>Guid</c>, no navigation to Hr - FR-INT-INV-001.</summary>
    public Guid EmployeeId { get; private set; }

    public static StockTransaction Record(
        Guid productId, Guid warehouseId, Guid batchId, decimal quantity, StockTransactionType transactionType,
        DateTime transactionDate, string sourceDocumentType, Guid sourceDocumentId, Guid employeeId,
        Guid? reversalOfTransactionId = null)
    {
        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        if (batchId == Guid.Empty)
        {
            throw new ArgumentException("Batch id is required.", nameof(batchId));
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

        return new StockTransaction(
            productId, warehouseId, batchId, quantity, transactionType, transactionDate, sourceDocumentType,
            sourceDocumentId, reversalOfTransactionId, employeeId);
    }
}
