using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Batches;

/// <summary>FR §7 (D-INV-002). ADR-INV-003: non-batch-tracked products still key stock by batch -
/// one implicit batch per product, created on first receipt, <c>BatchNumber = "(none)"</c>, null
/// expiry, so no query in the module branches on <c>IsBatchTracked</c>. <see cref="SupplierId"/>
/// is the receipt history ("what a supplier did supply"), distinct from
/// <c>Inventory.Domain.Suppliers.SupplierProduct</c>, the catalogue ("what a supplier can
/// supply") - design doc §3.</summary>
    
internal sealed class ProductBatch : Entity, IAuditable
{
    private ProductBatch()
    {
    }

    private ProductBatch(Guid productId, string batchNumber, DateOnly? expiryDate, DateOnly? productionDate, Guid? supplierId, Guid? sourceReceiptId, decimal? unitValue, Guid unitOfMeasureId)
    {
        ProductId = productId;
        UnitOfMeasureId = unitOfMeasureId;
        BatchNumber = batchNumber;
        ExpiryDate = expiryDate;
        ProductionDate = productionDate;
        SupplierId = supplierId;
        SourceReceiptId = sourceReceiptId;
        UnitValue = unitValue;
    }

    public Guid ProductId { get; private set; }

    /// <summary>UOM: the unit this batch's quantities are in. Stock is keyed (product, warehouse, batch), so the unit on
    /// the batch gives a separate balance per (product, unit) with no change to Stock or the ledger. Never changes.</summary>
    public Guid UnitOfMeasureId { get; private set; }
    public string BatchNumber { get; private set; } = null!;
    public DateOnly? ExpiryDate { get; private set; }
    public DateOnly? ProductionDate { get; private set; }
    public Guid? SupplierId { get; private set; }
    public Guid? SourceReceiptId { get; private set; }

    /// <summary>INV2 §2.1: the StockEntry (Receipt) that created this batch. Written by entry submit; the S5 migration
    /// backfills it from <see cref="SourceReceiptId"/> (kept until the post-sign-off cleanup).</summary>
    public Guid? SourceEntryId { get; private set; }

    public void LinkSourceEntry(Guid entryId) => SourceEntryId = entryId;
    public decimal? UnitValue { get; private set; }

    /// <summary>N9. Lets <c>ExpiryAlertJob</c> raise <c>StockExpiringSoon</c> once per batch
    /// rather than once per run, matching <c>Inventory.Domain.Products.ProductStockLevel.LowStockNotifiedAt</c>'s
    /// own dedup shape exactly.</summary>
    public DateTime? ExpiryNotifiedAt { get; private set; }

    /// <summary>The one implicit, never-expiring batch for a non-batch-tracked product
    /// (ADR-INV-003).</summary>
    public const string UntrackedBatchNumber = "(none)";

    public static Result<ProductBatch> Create(Guid productId, string batchNumber, DateOnly? expiryDate, DateOnly? productionDate, Guid? supplierId, Guid? sourceReceiptId, decimal? unitValue, Guid unitOfMeasureId)
    {
        if (productId == Guid.Empty || unitOfMeasureId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(batchNumber))
        {
            return DomainErrors.NumberRequired;
        }

        return new ProductBatch(productId, batchNumber, expiryDate, productionDate, supplierId, sourceReceiptId, unitValue, unitOfMeasureId);
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);

    public void MarkExpiryNotified(DateTime atUtc) => ExpiryNotifiedAt = atUtc;

    public void ClearExpiryNotification() => ExpiryNotifiedAt = null;
}
