using BuildingBlocks.Messaging;

namespace Inventory.Contracts.StockCounts;

// INV2 plan §2.6: the stock count (a periodic or reason count, or an opening balance). Reason and status travel as their
// enum names (Damaged, Lost, Expired, Periodic, DataEntry, TransitLoss, Other, Opening; Draft, Submitted, Cancelled).

public sealed record StockCountCreated(Guid Id, string Number, string Status);

/// <summary>Create loads the snapshot: every (product, batch) row with a non-zero balance (an untracked product as one row per unit,
/// summed across that unit's implicit batches); an opening count also lists every active product with a zero row.</summary>
public sealed record CreateStockCountCommand(Guid WarehouseId, DateOnly CountDate, bool IsOpening, string Reason, string? ReasonText, string? Notes)
    : ICommand<StockCountCreated>;

/// <summary>A row to set (<see cref="ItemId"/>) or add (<see cref="ProductId"/>, <see cref="BatchId"/> null for an untracked
/// product or a new opening batch). <see cref="CountedQuantity"/> null = not counted (left out at submit).</summary>
/// UOM: <see cref="UnitOfMeasureId"/> on an added row = the unit counted (null = the named batch's unit, else the
/// product's default); a row is (product, batch, unit).
public sealed record StockCountLineInput(
    Guid? ItemId, Guid? ProductId, Guid? BatchId, decimal? CountedQuantity, decimal? UnitValue = null, Guid? SupplierId = null,
    string? BatchNumber = null, DateOnly? ExpiryDate = null, Guid? UnitOfMeasureId = null);

public sealed record UpdateStockCountCommand(
    Guid Id, DateOnly CountDate, string Reason, string? ReasonText, string? Notes, IReadOnlyList<StockCountLineInput> Lines,
    IReadOnlyList<Guid>? RemoveItemIds) : ICommand;

public sealed record DeleteStockCountCommand(Guid Id) : ICommand;

public sealed record SubmitStockCountCommand(Guid Id) : ICommand<StockCountCreated>;

public sealed record CancelStockCountCommand(Guid Id, string Reason) : ICommand;

public sealed record StockCountSummary(
    Guid Id, string Number, Guid WarehouseId, DateOnly CountDate, bool IsOpening, string Reason, string Status, int LineCount,
    int CountedLines, decimal TotalDifference, Guid CreatedByEmployeeId, DateTime CreatedAtUtc);

public sealed record GetStockCountsQuery(
    Guid? WarehouseId = null, string? Status = null, bool? IsOpening = null, DateOnly? FromDate = null, DateOnly? ToDate = null,
    string? Q = null, int Page = 1, int PageSize = 20) : IQuery<StockCountPage>;

public sealed record StockCountPage(IReadOnlyList<StockCountSummary> Items, int TotalCount);

public sealed record GetStockCountQuery(Guid Id) : IQuery<StockCountDetail>;

public sealed record StockCountItemDetail(
    Guid Id, Guid ProductId, Guid? BatchId, string? BatchLabel, DateOnly? BatchExpiry, decimal SystemQuantity, decimal? CountedQuantity,
    decimal Difference, decimal? UnitValue, Guid? SupplierId, string? BatchNumber, DateOnly? ExpiryDate,
    Guid? UnitOfMeasureId = null, string? UnitNameAr = null, bool? AllowsFractions = null);

public sealed record StockCountLedgerRow(Guid Id, Guid ProductId, Guid BatchId, decimal Quantity, string TransactionType, DateTime TransactionDate);

public sealed record StockCountDetail(
    Guid Id, string Number, Guid WarehouseId, DateOnly CountDate, bool IsOpening, string Reason, string? ReasonText, string Status,
    string? Notes, Guid CreatedByEmployeeId, Guid? SubmittedByEmployeeId, DateTime? SubmittedAtUtc, Guid? CancelledByEmployeeId,
    DateTime? CancelledAtUtc, string? CancelReason, bool NeedsSecondConfirmer, IReadOnlyList<StockCountItemDetail> Items,
    IReadOnlyList<StockCountLedgerRow> Ledger, IReadOnlyList<string> AllowedActions);
