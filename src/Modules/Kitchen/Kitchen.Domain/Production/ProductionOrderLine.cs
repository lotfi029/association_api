using SharedKernel;

namespace Kitchen.Domain.Production;

/// <summary>Plan §1. <see cref="PlannedQty"/> comes from the recipe at Draft-create time
/// (D-KIT-14's ceil rule); <see cref="ActualQty"/> is editable while the order is Draft and is
/// what Produce (K7) actually allocates against.</summary>
internal sealed class ProductionOrderLine : Entity
{
    private ProductionOrderLine()
    {
    }

    private ProductionOrderLine(Guid orderId, Guid productId, decimal plannedQty, decimal actualQty)
    {
        OrderId = orderId;
        ProductId = productId;
        PlannedQty = plannedQty;
        ActualQty = actualQty;
    }

    public Guid OrderId { get; private set; }
    public Guid ProductId { get; private set; }
    public decimal PlannedQty { get; private set; }
    public decimal ActualQty { get; private set; }

    public static ProductionOrderLine Create(Guid orderId, Guid productId, decimal plannedQty)
    {
        if (orderId == Guid.Empty)
        {
            throw new ArgumentException("Order id is required.", nameof(orderId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (plannedQty <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(plannedQty), "Planned quantity must be positive.");
        }

        return new ProductionOrderLine(orderId, productId, plannedQty, plannedQty);
    }

    /// <summary>Draft-only - the caller checks the order's own status before calling.</summary>
    public void UpdateActualQuantity(decimal actualQty)
    {
        if (actualQty <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(actualQty), "Actual quantity must be positive.");
        }

        ActualQty = actualQty;
    }
}
