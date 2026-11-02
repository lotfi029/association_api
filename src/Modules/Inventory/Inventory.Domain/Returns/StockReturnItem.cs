using Inventory.Domain.Errors;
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

    public static Result<StockReturnItem> Create(Guid returnId, Guid productId, Guid batchId, decimal quantity)
    {
        if (returnId == Guid.Empty)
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

        if (quantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new StockReturnItem(returnId, productId, batchId, quantity);
    }
}
