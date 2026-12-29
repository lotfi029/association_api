using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Items;

/// <summary>J (R2, J3): one warehouse's levels of an item (a template: its variants together), in the stock unit.
/// <see cref="Reserved"/> = Draft issues and transfers out of the warehouse; <see cref="InTransit"/> = two-step transfers on
/// their way in; <see cref="OnOrder"/> = what open purchase orders still bring in; <see cref="Projected"/> =
/// OnHand − Reserved + InTransit + OnOrder. Deviation J-D3: the plan's "requested" (open kitchen material requests) is not an
/// Inventory figure since KV2 - a material request becomes a Draft transfer, so it is already in <see cref="Reserved"/>.
/// INV3-UA (U11): one row per (warehouse, stock unit) - a template whose variants have different units (a unit attribute)
/// gets one row per unit, never a sum across units; <see cref="UomId"/>/<see cref="UomNameAr"/> appended.</summary>
public sealed record ItemStockLevel(
    Guid WarehouseId, string WarehouseCode, string WarehouseNameAr, bool IsKitchenStore, decimal OnHand, decimal Reserved, decimal InTransit,
    decimal OnOrder, decimal? Minimum, decimal Projected, bool BelowMinimum, Guid? UomId = null, string? UomNameAr = null);

public sealed record GetItemStockLevelsQuery(Guid ItemId) : IQuery<IReadOnlyList<ItemStockLevel>>;

/// <summary>J (R4, J3 «الارتباطات»): counts of what is linked to an item, inside the caller's warehouse scope. Kind codes:
/// OpeningBalance, PurchaseReceipt, StockIssue, StockTransfer, StockAdjustment, PurchaseOrder, LendableUnit, Variant,
/// ReorderLevel. The web maps the codes to Arabic. association_docs#235: a count is the number of rows its list shows for the
/// item (<c>itemId</c> of the documents and the purchase orders, <c>productId</c> of the units), so every status counts.</summary>
public sealed record ItemConnection(string Kind, int Count);

public sealed record GetItemConnectionsQuery(Guid ItemId) : IQuery<IReadOnlyList<ItemConnection>>;
