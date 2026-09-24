using SharedKernel;

namespace Inventory.Domain.Transfers;

/// <summary>FR-TRF-002. <see cref="ReceivedQuantity"/> is nullable - only the dispatched
/// quantity is required at creation; the received quantity is confirmed later (N8), and a
/// shortfall between the two becomes a Transit Loss adjustment against the source
/// warehouse.</summary>
internal sealed class StockTransferItem : Entity, IAuditable
{
    private StockTransferItem()
    {
    }

    private StockTransferItem(Guid transferId, Guid productId, Guid batchId, decimal dispatchedQuantity)
    {
        TransferId = transferId;
        ProductId = productId;
        BatchId = batchId;
        DispatchedQuantity = dispatchedQuantity;
    }

    public Guid TransferId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid BatchId { get; private set; }
    public decimal DispatchedQuantity { get; private set; }
    public decimal? ReceivedQuantity { get; private set; }

    public static StockTransferItem Create(Guid transferId, Guid productId, Guid batchId, decimal dispatchedQuantity)
    {
        if (transferId == Guid.Empty)
        {
            throw new ArgumentException("Transfer id is required.", nameof(transferId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (batchId == Guid.Empty)
        {
            throw new ArgumentException("Batch id is required.", nameof(batchId));
        }

        if (dispatchedQuantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dispatchedQuantity), "Dispatched quantity must be positive.");
        }

        return new StockTransferItem(transferId, productId, batchId, dispatchedQuantity);
    }

    public void RecordReceivedQuantity(decimal receivedQuantity)
    {
        if (receivedQuantity < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(receivedQuantity), "Received quantity cannot be negative.");
        }

        ReceivedQuantity = receivedQuantity;
    }
}
