using Kitchen.Domain.Errors;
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

    public static Result<MaterialWriteOffLine> Create(Guid writeOffId, Guid productId, Guid sourceBatchId, Guid warehouseId, decimal quantity)
    {
        if (writeOffId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (productId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (sourceBatchId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (quantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new MaterialWriteOffLine(writeOffId, productId, sourceBatchId, warehouseId, quantity);
    }
}
