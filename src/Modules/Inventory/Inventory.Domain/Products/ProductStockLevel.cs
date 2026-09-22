using SharedKernel;

namespace Inventory.Domain.Products;

/// <summary>Per-product-per-warehouse minimum stock level, read by <c>LowStockJob</c> (N9).
/// Composite key <c>(ProductId, WarehouseId)</c> - no surrogate Id, matching WBF's shape.
/// <see cref="LowStockNotifiedAt"/> lets the job raise <c>LowStockReached</c> once per crossing
/// rather than once per run.</summary>
internal sealed class ProductStockLevel : IAuditable
{
    private ProductStockLevel()
    {
    }

    private ProductStockLevel(Guid productId, Guid warehouseId, decimal minimumQuantity)
    {
        ProductId = productId;
        WarehouseId = warehouseId;
        MinimumQuantity = minimumQuantity;
    }

    public Guid ProductId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public decimal MinimumQuantity { get; private set; }
    public DateTime? LowStockNotifiedAt { get; private set; }

    public static ProductStockLevel Create(Guid productId, Guid warehouseId, decimal minimumQuantity)
    {
        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        if (minimumQuantity < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumQuantity), "Minimum quantity cannot be negative.");
        }

        return new ProductStockLevel(productId, warehouseId, minimumQuantity);
    }

    public void SetMinimumQuantity(decimal minimumQuantity)
    {
        if (minimumQuantity < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumQuantity), "Minimum quantity cannot be negative.");
        }

        MinimumQuantity = minimumQuantity;
    }

    public void MarkLowStockNotified(DateTime atUtc) => LowStockNotifiedAt = atUtc;

    public void ClearLowStockNotification() => LowStockNotifiedAt = null;
}
