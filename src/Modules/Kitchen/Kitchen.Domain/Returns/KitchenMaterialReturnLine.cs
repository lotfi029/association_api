using Kitchen.Domain.Errors;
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

    public static Result<KitchenMaterialReturnLine> Create(Guid returnId, Guid productId, Guid sourceBatchId, Guid warehouseId, decimal quantity)
    {
        if (returnId == Guid.Empty)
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

        return new KitchenMaterialReturnLine(returnId, productId, sourceBatchId, warehouseId, quantity);
    }
}
