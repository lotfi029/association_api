using BuildingBlocks.Messaging;

namespace Inventory.Contracts.StockEntries;

// INV2-S5: the Family issue's stock-source picker (ported unchanged from the old distribution reads, DS-A A5/A6).

/// <summary>One stock source with stock in the warehouse. <see cref="SupplierType"/> is the Suppliers module's type name;
/// null for the association's own (unattributed) stock.</summary>
public sealed record StockSourceItem(
    string Source, Guid? SupplierId, string NameAr, string? SupplierType, decimal AvailableQuantity, int ProductCount);

/// <summary>Suppliers first by name, the association's unattributed stock last; only sources with stock above zero.</summary>
public sealed record GetStockSourcesQuery(Guid WarehouseId) : IQuery<IReadOnlyList<StockSourceItem>>;

/// <summary>One batch row the source allows, FEFO-ordered. UOM: with the batch's unit, so the form can offer only units the
/// product has stock in and never sums two units.</summary>
public sealed record AvailableStockRow(
    Guid ProductId, Guid BatchId, string BatchNumber, DateOnly? ExpiryDate, decimal Quantity,
    Guid? UnitOfMeasureId = null, string? UnitNameAr = null, bool? AllowsFractions = null);

public sealed record GetAvailableStockQuery(Guid WarehouseId, string? Source, Guid? SupplierId, Guid? ProductId)
    : IQuery<IReadOnlyList<AvailableStockRow>>;

/// <summary>INV2-S5 review R-1: one Family issue in a family's history (the old FR-DST-011 distribution history, ported).</summary>
public sealed record FamilyIssueHistoryItem(
    Guid Id, string Number, Guid FamilyId, Guid? SourceWarehouseId, DateOnly PostingDate, string Status, Guid? CreatedByEmployeeId,
    bool HasProof, string? Notes, string? StockSource, Guid? StockSourceSupplierId);

/// <summary>Optional page/pageSize - absent means the whole list (RV6).</summary>
public sealed record GetFamilyIssueHistoryQuery(Guid FamilyId, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<FamilyIssueHistoryItem>>;
