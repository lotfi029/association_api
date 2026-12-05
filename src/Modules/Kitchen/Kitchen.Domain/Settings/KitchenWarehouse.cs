using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Settings;

/// <summary>
/// KL-A6 (owner, 2026-12-05): one row of «مخازن المطبخ» - a V3 warehouse the kitchen works in. A production line picks its
/// warehouse only from this list; exactly one row is the default (the create window's first choice). Removing a row is a
/// configuration change, recorded as a BR-007 exception (the row is deleted; the audit log keeps who and when).
/// </summary>
internal sealed class KitchenWarehouse : Entity, IAuditable
{
    private KitchenWarehouse()
    {
    }

    public Guid WarehouseId { get; private set; }
    public bool IsDefault { get; private set; }
    public int SortOrder { get; private set; }

    public static Result<KitchenWarehouse> Create(Guid warehouseId, bool isDefault, int sortOrder)
    {
        if (warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new KitchenWarehouse { WarehouseId = warehouseId, IsDefault = isDefault, SortOrder = sortOrder };
    }

    public void SetDefault(bool isDefault) => IsDefault = isDefault;
}
