using BuildingBlocks.Messaging;

namespace Inventory.Contracts.StockEntries;

// INV2-S5: the Family issue's stock-source picker (ported unchanged from the old distribution reads, DS-A A5/A6).

/// <summary>One stock source with stock in the warehouse. <see cref="SupplierType"/> is the Suppliers module's type name;
/// null for the association's own (unattributed) stock.</summary>
public sealed record StockSourceItem(
    string Source, Guid? SupplierId, string NameAr, string? SupplierType, decimal AvailableQuantity, int ProductCount);

/// <summary>Suppliers first by name, the association's unattributed stock last; only sources with stock above zero.</summary>
public sealed record GetStockSourcesQuery(Guid WarehouseId) : IQuery<IReadOnlyList<StockSourceItem>>;

/// <summary>One batch row the source allows, FEFO-ordered.</summary>
public sealed record AvailableStockRow(Guid ProductId, Guid BatchId, string BatchNumber, DateOnly? ExpiryDate, decimal Quantity);

public sealed record GetAvailableStockQuery(Guid WarehouseId, string? Source, Guid? SupplierId, Guid? ProductId)
    : IQuery<IReadOnlyList<AvailableStockRow>>;
