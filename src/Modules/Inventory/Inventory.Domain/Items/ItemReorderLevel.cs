using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Items;

/// <summary>INV3 (ERD §3): the minimum quantity of an item in a warehouse, in its stock unit (was ProductStockLevel).</summary>
internal sealed class ItemReorderLevel : IAuditable
{
    private ItemReorderLevel()
    {
    }

    private ItemReorderLevel(Guid itemId, Guid warehouseId, decimal minQty)
    {
        ItemId = itemId;
        WarehouseId = warehouseId;
        MinQty = minQty;
    }

    public Guid ItemId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public decimal MinQty { get; private set; }
    public DateTime? LowStockNotifiedAt { get; private set; }

    // INV3-P2 SHIM (removed in P3): the pre-V3 names.
    public Guid ProductId => ItemId;
    public decimal MinimumQuantity => MinQty;

    public static Result<ItemReorderLevel> Create(Guid itemId, Guid warehouseId, decimal minQty)
    {
        if (itemId == Guid.Empty || warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return minQty < 0 ? DomainErrors.ValueOutOfRange : new ItemReorderLevel(itemId, warehouseId, minQty);
    }

    public Result SetMinQty(decimal minQty)
    {
        if (minQty < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        MinQty = minQty;
        return Result.Success();
    }

    public void MarkLowStockNotified(DateTime atUtc) => LowStockNotifiedAt = atUtc;

    public void ClearLowStockNotification() => LowStockNotifiedAt = null;
}
