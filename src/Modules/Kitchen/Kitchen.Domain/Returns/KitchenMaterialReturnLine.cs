using SharedKernel;

namespace Kitchen.Domain.Returns;

/// <summary>K6b, key amended by R6: each line names one exact <c>KitchenStock</c> row
/// (<see cref="ProductId"/>, <see cref="SourceBatchId"/>, <see cref="WarehouseId"/>) - the row's
/// own <c>Quantity</c> is the cap, enforced by a conditional decrement under a row lock at
/// confirm, with no received-minus-returned history arithmetic needed.</summary>
internal sealed class KitchenMaterialReturnLine : Entity
{
    private KitchenMaterialReturnLine()
    {
    }

    private KitchenMaterialReturnLine(Guid returnId, Guid productId, Guid sourceBatchId, Guid warehouseId, decimal quantity)
    {
        ReturnId = returnId;
        ProductId = productId;
        SourceBatchId = sourceBatchId;
        WarehouseId = warehouseId;
        Quantity = quantity;
    }

    public Guid ReturnId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid SourceBatchId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public decimal Quantity { get; private set; }

    public static KitchenMaterialReturnLine Create(Guid returnId, Guid productId, Guid sourceBatchId, Guid warehouseId, decimal quantity)
    {
        if (returnId == Guid.Empty)
        {
            throw new ArgumentException("Return id is required.", nameof(returnId));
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

        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be positive.");
        }

        return new KitchenMaterialReturnLine(returnId, productId, sourceBatchId, warehouseId, quantity);
    }
}
