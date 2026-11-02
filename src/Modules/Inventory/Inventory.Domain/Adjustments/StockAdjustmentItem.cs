using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Adjustments;

/// <summary>FR-ADJ-001. <see cref="SystemQuantity"/> is the stock-as-recorded snapshot at the
/// moment the line was added; <see cref="CountedQuantity"/> is what the physical count found.
/// <para>
/// <b>INV-FIX-2/C5(b): <see cref="BatchId"/> is nullable.</b> A tracked product's line always
/// names a real batch, unchanged. An UNTRACKED product's line counts the product as a whole in
/// the warehouse - its <see cref="SystemQuantity"/> is the SUM across every one of that product's
/// implicit batches there (D1's own per-supplier/unit-value split means an untracked product can
/// have several), and confirm decides which implicit batch(es) actually move
/// (<c>ConfirmAdjustmentHandler</c>'s own doc comment). A caller-supplied batch on an untracked
/// line is meaningless and rejected at add time, not silently accepted and ignored.
/// </para>
/// </summary>
internal sealed class StockAdjustmentItem : Entity, IAuditable
{
    private StockAdjustmentItem()
    {
    }

    private StockAdjustmentItem(Guid adjustmentId, Guid productId, Guid? batchId, decimal systemQuantity, decimal countedQuantity)
    {
        AdjustmentId = adjustmentId;
        ProductId = productId;
        BatchId = batchId;
        SystemQuantity = systemQuantity;
        CountedQuantity = countedQuantity;
    }

    public Guid AdjustmentId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? BatchId { get; private set; }
    public decimal SystemQuantity { get; private set; }
    public decimal CountedQuantity { get; private set; }

    public static Result<StockAdjustmentItem> Create(Guid adjustmentId, Guid productId, Guid? batchId, decimal systemQuantity, decimal countedQuantity)
    {
        if (adjustmentId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (productId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (batchId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (systemQuantity < 0 || countedQuantity < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new StockAdjustmentItem(adjustmentId, productId, batchId, systemQuantity, countedQuantity);
    }
}
