using SharedKernel;

namespace Inventory.Domain.KitchenIssues;

/// <summary>K6b. <see cref="SourceBatchId"/> is the original Inventory batch the returned
/// material came from (the event's own line payload names it, D-KIT-18: goods go back into the
/// SAME Inventory batch, never a fresh one).</summary>
internal sealed class KitchenReturnReceiptItem : Entity
{
    private KitchenReturnReceiptItem()
    {
    }

    private KitchenReturnReceiptItem(Guid receiptId, Guid productId, Guid sourceBatchId, decimal returnedQty)
    {
        ReceiptId = receiptId;
        ProductId = productId;
        SourceBatchId = sourceBatchId;
        ReturnedQty = returnedQty;
    }

    public Guid ReceiptId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid SourceBatchId { get; private set; }
    public decimal ReturnedQty { get; private set; }
    public decimal? ReceivedQty { get; private set; }

    public static KitchenReturnReceiptItem Create(Guid receiptId, Guid productId, Guid sourceBatchId, decimal returnedQty)
    {
        if (receiptId == Guid.Empty)
        {
            throw new ArgumentException("Receipt id is required.", nameof(receiptId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (sourceBatchId == Guid.Empty)
        {
            throw new ArgumentException("Source batch id is required.", nameof(sourceBatchId));
        }

        if (returnedQty <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(returnedQty), "Returned quantity must be positive.");
        }

        return new KitchenReturnReceiptItem(receiptId, productId, sourceBatchId, returnedQty);
    }

    /// <summary>K6b. Caller validates <c>receivedQty &lt;= ReturnedQty</c> before calling.</summary>
    public void Receive(decimal receivedQty) => ReceivedQty = receivedQty;
}
