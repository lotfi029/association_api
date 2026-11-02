using Inventory.Domain.Errors;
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

    public static Result<ProductStockLevel> Create(Guid productId, Guid warehouseId, decimal minimumQuantity)
    {
        if (productId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (minimumQuantity < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new ProductStockLevel(productId, warehouseId, minimumQuantity);
    }

    public Result SetMinimumQuantity(decimal minimumQuantity)
    {
        if (minimumQuantity < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        MinimumQuantity = minimumQuantity;

        return Result.Success();
    }

    public void MarkLowStockNotified(DateTime atUtc) => LowStockNotifiedAt = atUtc;

    public void ClearLowStockNotification() => LowStockNotifiedAt = null;
}
