using Kitchen.Domain.Enums;
using SharedKernel;

namespace Kitchen.Domain.Production;

/// <summary>Plan §1. The FEFO result, written at Produce time (K7) - what the costing is computed
/// from.</summary>
internal sealed class ProductionConsumption : Entity
{
    private ProductionConsumption()
    {
    }

    private ProductionConsumption(Guid orderId, Guid productId, Guid sourceBatchId, Guid warehouseId, decimal quantity, decimal? unitValue)
    {
        OrderId = orderId;
        ProductId = productId;
        SourceBatchId = sourceBatchId;
        WarehouseId = warehouseId;
        Quantity = quantity;
        UnitValue = unitValue;
    }

    public Guid OrderId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid SourceBatchId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal? UnitValue { get; private set; }

    /// <summary>FIX-2 (B3): for an unvalued row, the E4 unit estimate frozen at produce (null when there was none);
    /// null on a valued row.</summary>
    public decimal? EstimatedUnitValue { get; private set; }

    /// <summary>FIX-2 (B3): where <see cref="EstimatedUnitValue"/> came from; null on a valued row (actual).</summary>
    public ConsumptionEstimateSource? EstimateSource { get; private set; }

    /// <summary>KX (X-D19): copied from the order line at Produce - an overhead extra's consumption stays out of the
    /// order's <c>TotalCost</c> and is reported only through <c>OverheadCost</c>.</summary>
    public bool ChargeToOverhead { get; private set; }

    public void MarkOverhead() => ChargeToOverhead = true;

    public void FreezeEstimate(decimal? estimatedUnitValue, ConsumptionEstimateSource source)
    {
        EstimatedUnitValue = estimatedUnitValue;
        EstimateSource = source;
    }

    public static ProductionConsumption Create(Guid orderId, Guid productId, Guid sourceBatchId, Guid warehouseId, decimal quantity, decimal? unitValue)
    {
        if (orderId == Guid.Empty)
        {
            throw new ArgumentException("Order id is required.", nameof(orderId));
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

        return new ProductionConsumption(orderId, productId, sourceBatchId, warehouseId, quantity, unitValue);
    }
}
