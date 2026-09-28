using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Warehouses;

/// <summary>KS-A1 (S9): one kitchen store in the overview shown in both the inventory and the kitchen
/// module. <see cref="OpenPurchaseOrders"/> and <see cref="OrdersAwaitingPurchase"/> are filled from
/// KS-A2 on (purchase orders do not exist before it). The two <c>CanOperate…</c> flags are this
/// caller's, evaluated with the same rule the write guard enforces.</summary>
public sealed record KitchenStoreOverviewItem(
    Guid WarehouseId, string Code, string NameAr, bool IsActive, Guid KitchenId, string? KitchenNameAr,
    int ProductsInStock, int LowStockCount, int ExpiringSoonCount, int ExpiredCount,
    int OpenMaterialRequests, int OpenPurchaseOrders, int OrdersAwaitingPurchase, DateOnly? LastReceiptDate,
    bool CanOperateFromInventory, bool CanOperateFromKitchen);

/// <summary>KS-A1 (S9): <see cref="ManagedFrom"/> is the live <c>KitchenStoreManagedFrom</c> value;
/// the top-level flags are true when the caller may operate at least one listed store from that side.</summary>
public sealed record KitchenStoreOverview(
    string ManagedFrom, bool CanOperateFromInventory, bool CanOperateFromKitchen, IReadOnlyList<KitchenStoreOverviewItem> Stores);

public sealed record GetKitchenStoreOverviewQuery(Guid? KitchenId) : IQuery<KitchenStoreOverview>;
