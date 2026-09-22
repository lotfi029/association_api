using SharedKernel;

namespace Inventory.Domain.Returns;

internal sealed class StockReturnItem : Entity, IAuditable
{
    private StockReturnItem()
    {
    }

    private StockReturnItem(Guid returnId, Guid productId, Guid batchId, decimal quantity)
    {
        ReturnId = returnId;
        ProductId = productId;
        BatchId = batchId;
        Quantity = quantity;
    }

    public Guid ReturnId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid BatchId { get; private set; }
    public decimal Quantity { get; private set; }

    public static StockReturnItem Create(Guid returnId, Guid productId, Guid batchId, decimal quantity)
    {
        if (returnId == Guid.Empty)
        {
            throw new ArgumentException("Return id is required.", nameof(returnId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (batchId == Guid.Empty)
        {
            throw new ArgumentException("Batch id is required.", nameof(batchId));
        }

        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be positive.");
        }

        return new StockReturnItem(returnId, productId, batchId, quantity);
    }
}
