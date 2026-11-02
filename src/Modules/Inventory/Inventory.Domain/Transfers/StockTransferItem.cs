using Inventory.Domain.Errors;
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

    public static Result<StockTransferItem> Create(Guid transferId, Guid productId, Guid batchId, decimal dispatchedQuantity)
    {
        if (transferId == Guid.Empty)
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

        if (dispatchedQuantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new StockTransferItem(transferId, productId, batchId, dispatchedQuantity);
    }

    public Result RecordReceivedQuantity(decimal receivedQuantity)
    {
        if (receivedQuantity < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        ReceivedQuantity = receivedQuantity;

        return Result.Success();
    }
}
