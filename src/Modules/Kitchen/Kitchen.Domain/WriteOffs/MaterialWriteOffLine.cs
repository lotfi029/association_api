using SharedKernel;

namespace Kitchen.Domain.WriteOffs;

/// <summary>Plan §1, key amended by R6: each line names one exact <c>KitchenStock</c> row
/// (<see cref="ProductId"/>, <see cref="SourceBatchId"/>, <see cref="WarehouseId"/>).</summary>
internal sealed class MaterialWriteOffLine : Entity
{
    private MaterialWriteOffLine()
    {
    }

    private MaterialWriteOffLine(Guid writeOffId, Guid productId, Guid sourceBatchId, Guid warehouseId, decimal quantity)
    {
        WriteOffId = writeOffId;
        ProductId = productId;
        SourceBatchId = sourceBatchId;
        WarehouseId = warehouseId;
        Quantity = quantity;
    }

    public Guid WriteOffId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid SourceBatchId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public decimal Quantity { get; private set; }

    public static MaterialWriteOffLine Create(Guid writeOffId, Guid productId, Guid sourceBatchId, Guid warehouseId, decimal quantity)
    {
        if (writeOffId == Guid.Empty)
        {
            throw new ArgumentException("Write-off id is required.", nameof(writeOffId));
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

        return new MaterialWriteOffLine(writeOffId, productId, sourceBatchId, warehouseId, quantity);
    }
}
