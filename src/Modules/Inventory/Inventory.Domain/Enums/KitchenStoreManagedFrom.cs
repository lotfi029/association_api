namespace Inventory.Domain.Enums;

/// <summary>KS-A1 (S6/D2): which module may operate the kitchen stores - the value of the
/// <c>Inventory.KitchenStoreManagedFrom</c> setting, enforced by <c>WarehouseScopeGuard</c>.</summary>
internal enum KitchenStoreManagedFrom : byte
{
    Kitchen = 1,
    Inventory = 2,
    Both = 3,
}
