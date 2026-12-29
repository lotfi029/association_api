using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Reports;

// INV3 P5: the stock reports (plan §P5). Quantities are in each item's stock unit, values in money. Every report is
// warehouse-scoped; ?format=csv needs Inventory.Reports.Export (checked at the endpoint, before the query).
// association_docs#249: without Inventory.Reports.View every rate and value is null, in the export too; the quantities stay.
// Sort (the web's column key, "-" before it for descending) orders every row and the export; none = the report's own order.

public sealed record StockLedgerRow(
    Guid Id, DateOnly PostingDate, string VoucherType, string VoucherTypeAr, Guid VoucherId, string VoucherNo, Guid ItemId, string ItemCode,
    string ItemNameAr, Guid WarehouseId, string WarehouseNameAr, decimal Qty, decimal? IncomingRate, decimal? ValuationRate, decimal? ValueDifference,
    decimal QtyAfter, decimal? ValueAfter, bool IsReversal);

/// <summary><see cref="OpeningQty"/>/<see cref="OpeningValue"/>: the filtered keys' balance before <c>from</c> (null without
/// <c>from</c>). <see cref="TotalCount"/> counts every row; <see cref="Rows"/> is the page (every row on export).</summary>
public sealed record StockLedgerReport(decimal? OpeningQty, decimal? OpeningValue, int TotalCount, IReadOnlyList<StockLedgerRow> Rows);

public sealed record GetStockLedgerQuery(
    Guid? ItemId, Guid? TemplateId, Guid? WarehouseId, string? VoucherType, DateOnly? From, DateOnly? To, int? Page, int? PageSize, bool Export = false,
    string? Sort = null)
    : IQuery<StockLedgerReport>;

/// <summary>One group of the balance report. <see cref="Id"/>/<see cref="Code"/> name the item, template, group or warehouse.
/// <see cref="MinQty"/>/<see cref="BelowMinimum"/> are set for groupBy=item only.</summary>
/// <summary>INV3-UA (U11): <see cref="StockUomId"/>/<see cref="StockUomNameAr"/> appended - the row's stock unit, null when the row
/// sums items of different units (a warehouse or group total with no item filter; its quantity then mixes units, its value
/// doesn't). A template row and any row of named items (<c>itemIds</c>) is one per unit, never a sum across units.</summary>
public sealed record StockBalanceRow(
    Guid Id, string? Code, string NameAr, decimal Qty, decimal? Value, decimal? Rate, decimal? MinQty, bool BelowMinimum,
    Guid? StockUomId = null, string? StockUomNameAr = null);

public sealed record StockBalanceReport(DateOnly AsOf, string GroupBy, decimal? TotalValue, int TotalCount, IReadOnlyList<StockBalanceRow> Rows);

/// <summary><see cref="GroupBy"/>: item (default) | template | group | warehouse. <see cref="AsOf"/> before today sums the
/// ledger; today (or none) reads the balances. INV3-W AF-10: <see cref="ItemIds"/> (≤ 200) narrows to those items; a
/// template's id takes in its variants.</summary>
public sealed record GetStockBalanceQuery(
    Guid? WarehouseId, Guid? GroupId, bool BelowMinimum, string? GroupBy, DateOnly? AsOf, int? Page, int? PageSize, bool Export = false,
    IReadOnlyList<Guid>? ItemIds = null, string? Sort = null)
    : IQuery<StockBalanceReport>;

/// <summary>association_docs#235: <see cref="TemplateId"/> appended - the item whose variant the row is about, null for the
/// others. association_docs#242: <see cref="OnOrder"/> appended - what confirmed purchase orders (in progress or partly
/// received) still bring to that warehouse, in the stock unit; a draft is not on order.</summary>
public sealed record LowStockRow(
    Guid ItemId, string ItemCode, string ItemNameAr, Guid WarehouseId, string WarehouseNameAr, decimal Qty, decimal MinQty, decimal Shortfall,
    Guid? TemplateId = null, decimal OnOrder = 0);

/// <summary>association_docs#235: <see cref="ItemIds"/> (≤ 200) narrows to those items; a template's id takes in its variants.</summary>
public sealed record GetLowStockQuery(
    Guid? WarehouseId, int? Page, int? PageSize, bool Export = false, string? Sort = null, IReadOnlyList<Guid>? ItemIds = null)
    : IQuery<IReadOnlyList<LowStockRow>>;

/// <summary>Issues to a family net of their returns, in the posting-date range: documents, quantity and value issued minus
/// returned.</summary>
public sealed record IssuesByFamilyRow(Guid FamilyId, string? FamilyNumber, string? FamilyNameAr, int Documents, decimal Qty, decimal Value);

public sealed record GetIssuesByFamilyQuery(Guid? FamilyId, DateOnly? From, DateOnly? To, int? Page, int? PageSize, bool Export = false, string? Sort = null)
    : IQuery<IReadOnlyList<IssuesByFamilyRow>>;

/// <summary>Receipts from a supplier or donor net of their returns. <see cref="Kind"/> is Purchase or Donation.</summary>
public sealed record ReceiptsBySupplierRow(Guid SupplierId, string? SupplierNameAr, string Kind, string KindAr, int Documents, decimal Qty, decimal Value);

public sealed record GetReceiptsBySupplierQuery(
    Guid? SupplierId, string? Kind, DateOnly? From, DateOnly? To, int? Page, int? PageSize, bool Export = false, string? Sort = null)
    : IQuery<IReadOnlyList<ReceiptsBySupplierRow>>;

/// <summary>The inventory dashboard (plan §P5): stock value in the main warehouses and in kitchen stores, drafts per document type,
/// transfers in transit, donations received this month (count, value). association_docs#248, the five figures of «نظرة عامة», each the
/// number of rows of its list: <see cref="ItemCount"/> (active items, one with variants once, whatever the warehouse),
/// <see cref="BelowMinimum"/> (such items under their reorder level, once however many warehouses or variants),
/// <see cref="DevicesWithFamilies"/>, and <see cref="ReceiptsThisMonth"/> / <see cref="IssuesThisMonth"/> (finished documents dated
/// this month up to today, returns too).</summary>
public sealed record InventoryDashboard(
    decimal? StockValue, decimal? KitchenStoreValue, int BelowMinimum, IReadOnlyDictionary<string, int> DraftsByType, int InTransit,
    int DonationsThisMonth, decimal? DonationsThisMonthValue, int ItemCount, int DevicesWithFamilies, int ReceiptsThisMonth, int IssuesThisMonth);

public sealed record GetInventoryDashboardQuery(Guid? WarehouseId) : IQuery<InventoryDashboard>;
