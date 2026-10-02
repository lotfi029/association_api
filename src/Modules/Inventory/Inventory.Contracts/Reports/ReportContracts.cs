using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Reports;

// FR-RPT-001..013. Every query takes the warehouseId/supplierId filter pair (§2.7) where the
// report's own subject has one, plus zero-based Page/PageSize (Hr's own established pagination
// shape - a bespoke ListPage(Items, TotalCount) per report, not a generic PagedResult<T>, matching
// GetEmployeesQuery's own precedent). Every report is gated by Inventory.Reports.View.
//
// INV-FIX-5/H6: N9's own "Inventory.Reports.Export is a frontend-only gate... not backend work
// here" is reversed by the implementation review - each query below now also carries an
// `Export` flag (default false), checked server-side by its endpoint before the query even
// reaches its own handler, and used by that query's own validator (BuildingBlocks.Validation's
// ApplyExportAwarePagingRules) to raise the PageSize cap from 200 to 5000 only when true.

/// <summary><paramref name="SupplierId"/>/<paramref name="UnitValue"/> (INV-FIX-2/C5(c)) - see
/// <c>StockLevelItem</c>'s own identical note.</summary>
public sealed record CurrentStockRow(Guid ProductId, Guid WarehouseId, Guid BatchId, string BatchNumber, DateOnly? ExpiryDate, decimal Quantity, Guid? SupplierId, decimal? UnitValue);
public sealed record CurrentStockListPage(IReadOnlyList<CurrentStockRow> Items, int TotalCount);
public sealed record GetCurrentStockReportQuery(Guid? WarehouseId, Guid? SupplierId, Guid? CategoryId, Guid? ProductId, bool IncludeZero, int Page, int PageSize, bool Export = false, string? Kind = null) : IQuery<CurrentStockListPage>;

public sealed record StockMovementRow(Guid Id, Guid ProductId, Guid WarehouseId, Guid BatchId, decimal Quantity, string TransactionType, DateTime TransactionDate, string SourceDocumentType, Guid SourceDocumentId, Guid EmployeeId);
public sealed record StockMovementListPage(IReadOnlyList<StockMovementRow> Items, int TotalCount);
public sealed record GetStockMovementReportQuery(DateOnly? FromDate, DateOnly? ToDate, Guid? WarehouseId, Guid? SupplierId, Guid? ProductId, string? TransactionType, int Page, int PageSize, bool Export = false, string? Kind = null) : IQuery<StockMovementListPage>;

// No SupplierId - ProductStockLevel (a per-product-per-warehouse minimum) carries no batch and
// so no supplier reference of its own; a documented exemption from §2.7's pair, matching
// GetLowStockReportHandler's own existing note that it isn't one of the seven warehouse-scoped
// entities either.
public sealed record LowStockRow(Guid ProductId, Guid WarehouseId, decimal CurrentQuantity, decimal MinimumQuantity);
public sealed record LowStockListPage(IReadOnlyList<LowStockRow> Items, int TotalCount);
public sealed record GetLowStockReportQuery(Guid? WarehouseId, Guid? CategoryId, int Page, int PageSize, bool Export = false, string? Kind = null) : IQuery<LowStockListPage>;

public sealed record ExpiringStockRow(Guid BatchId, Guid ProductId, Guid WarehouseId, string BatchNumber, DateOnly ExpiryDate, decimal Quantity);
public sealed record ExpiringStockListPage(IReadOnlyList<ExpiringStockRow> Items, int TotalCount);
public sealed record GetExpiringStockReportQuery(Guid? WarehouseId, Guid? SupplierId, int? DaysAhead, int Page, int PageSize, bool Export = false, string? Kind = null) : IQuery<ExpiringStockListPage>;

public sealed record SupplierHistoryRow(Guid ReceiptId, string ReceiptNumber, Guid SupplierId, Guid WarehouseId, DateOnly ReceiptDate, Guid ProductId, decimal Quantity, decimal? UnitValue);
public sealed record SupplierHistoryListPage(IReadOnlyList<SupplierHistoryRow> Items, int TotalCount);
public sealed record GetSupplierHistoryReportQuery(Guid? WarehouseId, Guid? SupplierId, string? SupplierType, DateOnly? FromDate, DateOnly? ToDate, int Page, int PageSize, bool Export = false, string? Kind = null) : IQuery<SupplierHistoryListPage>;

public sealed record DistributionReportRow(Guid DistributionId, string DistributionNumber, Guid WarehouseId, Guid BeneficiaryId, DateOnly DistributionDate, Guid ProductId, decimal Quantity);
public sealed record DistributionReportListPage(IReadOnlyList<DistributionReportRow> Items, int TotalCount);
public sealed record GetDistributionReportQuery(DateOnly? FromDate, DateOnly? ToDate, Guid? WarehouseId, Guid? SupplierId, Guid? ProductId, Guid? BeneficiaryId, int Page, int PageSize, bool Export = false) : IQuery<DistributionReportListPage>;

// No warehouseId/supplierId - a Need carries neither (BeneficiaryNeed has no WarehouseId column
// at all, N1's own shape), so this report's subject has no filter to apply.
public sealed record NeedsFulfilmentRow(Guid NeedId, Guid BeneficiaryId, Guid ProductId, DateOnly PeriodStart, DateOnly? PeriodEnd, decimal Entitlement, decimal Issued, decimal Shortfall);
public sealed record NeedsFulfilmentListPage(IReadOnlyList<NeedsFulfilmentRow> Items, int TotalCount);
public sealed record GetNeedsFulfilmentReportQuery(DateOnly? EvaluatedAt, Guid? CaseTypeId, Guid? ProductId, int Page, int PageSize, bool Export = false) : IQuery<NeedsFulfilmentListPage>;

public sealed record BeneficiaryAssistanceRow(Guid DistributionId, string DistributionNumber, DateOnly DistributionDate, Guid WarehouseId, Guid ProductId, decimal Quantity);
public sealed record BeneficiaryAssistanceListPage(IReadOnlyList<BeneficiaryAssistanceRow> Items, int TotalCount);
public sealed record GetBeneficiaryAssistanceReportQuery(Guid BeneficiaryId, Guid? WarehouseId, Guid? SupplierId, DateOnly? FromDate, DateOnly? ToDate, int Page, int PageSize, bool Export = false) : IQuery<BeneficiaryAssistanceListPage>;

public sealed record AidValueRow(Guid CategoryId, decimal ValuedQuantity, decimal TotalValue, decimal UnvaluedQuantity);
public sealed record AidValueListPage(IReadOnlyList<AidValueRow> Items, int TotalCount);
public sealed record GetAidValueReportQuery(DateOnly? FromDate, DateOnly? ToDate, Guid? CategoryId, Guid? WarehouseId, Guid? SupplierId, int Page, int PageSize, bool Export = false) : IQuery<AidValueListPage>;

/// <summary>INV-FIX-7/R11: <paramref name="TotalDifference"/> (sum of every line's own
/// <c>Counted - System</c>) and <paramref name="LineCount"/> close the gap INV-FIX-3 disclosed and
/// left open - the report previously carried no quantity at all, so H3's own transit-loss fix (a
/// negative <c>TotalDifference</c>) was invisible here, verifiable only by querying
/// <c>StockAdjustmentItems</c> directly.</summary>
public sealed record AdjustmentReportRow(
    Guid AdjustmentId, string AdjustmentNumber, Guid WarehouseId, DateOnly AdjustmentDate, string Reason, string Status,
    decimal TotalDifference, int LineCount);
public sealed record AdjustmentReportListPage(IReadOnlyList<AdjustmentReportRow> Items, int TotalCount);
public sealed record GetAdjustmentReportQuery(DateOnly? FromDate, DateOnly? ToDate, Guid? WarehouseId, Guid? SupplierId, string? Reason, int Page, int PageSize, bool Export = false, string? Kind = null) : IQuery<AdjustmentReportListPage>;

// WarehouseId (matching EITHER side, same as ApplyWarehouseScope(StockTransfer)'s own rule) is
// additional to the existing, more precise SourceWarehouseId/DestinationWarehouseId pair, not a
// replacement for it - both stay, since a caller distinguishing source from destination is a real
// use case §2.7 doesn't ask to remove.
public sealed record TransferReportRow(Guid TransferId, string TransferNumber, Guid SourceWarehouseId, Guid DestinationWarehouseId, string Status, DateOnly? DispatchDate, DateOnly? ReceiptDate);
public sealed record TransferReportListPage(IReadOnlyList<TransferReportRow> Items, int TotalCount);
public sealed record GetTransferReportQuery(DateOnly? FromDate, DateOnly? ToDate, Guid? WarehouseId, Guid? SupplierId, Guid? SourceWarehouseId, Guid? DestinationWarehouseId, string? Status, int Page, int PageSize, bool Export = false, string? Kind = null) : IQuery<TransferReportListPage>;

// No warehouseId - deliberately org-wide by design (GetBatchTraceabilityReportHandler's own doc
// comment): traceability spans every warehouse a batch ever moved through. No supplierId either -
// the batch itself already pins the supplier (ProductBatch.SupplierId, in the response), so a
// second filter on the same axis as the lookup key would be redundant.
public sealed record BatchTraceRow(DateTime TransactionDate, string TransactionType, Guid WarehouseId, decimal Quantity, string SourceDocumentType, Guid SourceDocumentId, Guid EmployeeId);
public sealed record BatchTraceReport(Guid BatchId, Guid ProductId, string BatchNumber, DateOnly? ExpiryDate, IReadOnlyList<BatchTraceRow> Transactions);
public sealed record GetBatchTraceabilityReportQuery(Guid? BatchId, Guid? ProductId, string? BatchNumber, int? Page = null, int? PageSize = null) : IQuery<BatchTraceReport>;

// No warehouseId - a supplier-product catalogue link has no warehouse of its own (N3's own
// established master-data-is-unscoped precedent, unchanged by §2.7).
public sealed record SupplierCatalogueRow(Guid SupplierId, Guid ProductId, string? SupplierSku, bool IsPreferred, decimal? LastKnownUnitValue);
public sealed record SupplierCatalogueListPage(IReadOnlyList<SupplierCatalogueRow> Items, int TotalCount);
public sealed record GetSupplierCatalogueReportQuery(Guid? SupplierId, string? SupplierType, Guid? CategoryId, Guid? ProductId, int Page, int PageSize, bool Export = false) : IQuery<SupplierCatalogueListPage>;

/// <summary>FR-DSH-001. Scope-respecting: every count/value is narrowed to the caller's own
/// warehouse scope, matching every list endpoint elsewhere - EXCEPT <c>NeedsDueThisPeriod</c>,
/// which is org-wide by decision (INV-FIX-7/R15: this doc comment previously said "every" with no
/// exception). A <c>BeneficiaryNeed</c> has no <c>WarehouseId</c> of its own, so its history spans
/// every warehouse that ever served the beneficiary - see
/// <c>GetInventoryDashboardHandler</c>'s own doc comment.</summary>
public sealed record InventoryDashboard(
    decimal TotalStockValue, int ProductsBelowMinimum, int BatchesExpiringSoon, int DistributionsThisMonth,
    int BeneficiariesServedThisMonth, int NeedsDueThisPeriod);

/// <summary>KS-A1 (S3): <paramref name="Kind"/> - Main (default), Kitchen or All.</summary>
public sealed record GetInventoryDashboardQuery(string? Kind = null) : IQuery<InventoryDashboard>;
