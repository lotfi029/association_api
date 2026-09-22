using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Reports;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Enums;
using Inventory.Domain.Transfers;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Reports;

/// <summary>FR-RPT-002. The full ledger, filtered - insert-only, so a page of it is always exactly
/// what was ever written (FR-TRX-003).</summary>
internal sealed class GetStockMovementReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetStockMovementReportQuery, StockMovementListPage>
{
    public async Task<Result<StockMovementListPage>> HandleAsync(GetStockMovementReportQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Stock.StockTransaction> transactions = db.StockTransactions.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .ApplyWarehouseFilter(query.WarehouseId)
            .ApplySupplierFilter(db, query.SupplierId);

        if (query.FromDate is { } fromDate)
        {
            transactions = transactions.Where(t => t.TransactionDate >= fromDate.ToDateTime(TimeOnly.MinValue));
        }

        if (query.ToDate is { } toDate)
        {
            transactions = transactions.Where(t => t.TransactionDate < toDate.AddDays(1).ToDateTime(TimeOnly.MinValue));
        }

        if (query.ProductId is { } productId)
        {
            transactions = transactions.Where(t => t.ProductId == productId);
        }

        if (query.TransactionType is not null && Enum.TryParse(query.TransactionType, out StockTransactionType type))
        {
            transactions = transactions.Where(t => t.TransactionType == type);
        }

        int totalCount = await transactions.CountAsync(ct);
        List<StockMovementRow> items = await transactions
            .OrderByDescending(t => t.TransactionDate)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(t => new StockMovementRow(t.Id, t.ProductId, t.WarehouseId, t.BatchId, t.Quantity, t.TransactionType.ToString(), t.TransactionDate, t.SourceDocumentType, t.SourceDocumentId, t.EmployeeId))
            .ToListAsync(ct);

        return Result.Success(new StockMovementListPage(items, totalCount));
    }
}

/// <summary>FR-RPT-010.</summary>
internal sealed class GetAdjustmentReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetAdjustmentReportQuery, AdjustmentReportListPage>
{
    public async Task<Result<AdjustmentReportListPage>> HandleAsync(GetAdjustmentReportQuery query, CancellationToken ct = default)
    {
        IQueryable<StockAdjustment> adjustments = db.StockAdjustments.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .ApplyWarehouseFilter(query.WarehouseId)
            .ApplySupplierFilter(db, query.SupplierId);

        if (query.FromDate is { } fromDate)
        {
            adjustments = adjustments.Where(a => a.AdjustmentDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            adjustments = adjustments.Where(a => a.AdjustmentDate <= toDate);
        }

        if (query.Reason is not null && Enum.TryParse(query.Reason, out AdjustmentReason reason))
        {
            adjustments = adjustments.Where(a => a.Reason == reason);
        }

        int totalCount = await adjustments.CountAsync(ct);
        List<AdjustmentReportRow> items = await adjustments
            .OrderByDescending(a => a.AdjustmentNumber)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(a => new AdjustmentReportRow(a.Id, a.AdjustmentNumber, a.WarehouseId, a.AdjustmentDate, a.Reason.ToString(), a.Status.ToString()))
            .ToListAsync(ct);

        return Result.Success(new AdjustmentReportListPage(items, totalCount));
    }
}

/// <summary>FR-RPT-011. In scope if either side (source or destination) is kept, matching
/// <c>ApplyWarehouseScope(StockTransfer)</c>'s own two-sided rule.</summary>
internal sealed class GetTransferReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetTransferReportQuery, TransferReportListPage>
{
    public async Task<Result<TransferReportListPage>> HandleAsync(GetTransferReportQuery query, CancellationToken ct = default)
    {
        IQueryable<StockTransfer> transfers = db.StockTransfers.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .ApplyWarehouseFilter(query.WarehouseId)
            .ApplySupplierFilter(db, query.SupplierId);

        if (query.FromDate is { } fromDate)
        {
            transfers = transfers.Where(t => t.DispatchDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            transfers = transfers.Where(t => t.DispatchDate <= toDate);
        }

        if (query.SourceWarehouseId is { } sourceWarehouseId)
        {
            transfers = transfers.Where(t => t.SourceWarehouseId == sourceWarehouseId);
        }

        if (query.DestinationWarehouseId is { } destinationWarehouseId)
        {
            transfers = transfers.Where(t => t.DestinationWarehouseId == destinationWarehouseId);
        }

        if (query.Status is not null && Enum.TryParse(query.Status, out TransferStatus status))
        {
            transfers = transfers.Where(t => t.Status == status);
        }

        int totalCount = await transfers.CountAsync(ct);
        List<TransferReportRow> items = await transfers
            .OrderByDescending(t => t.TransferNumber)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(t => new TransferReportRow(t.Id, t.TransferNumber, t.SourceWarehouseId, t.DestinationWarehouseId, t.Status.ToString(), t.DispatchDate, t.ReceiptDate))
            .ToListAsync(ct);

        return Result.Success(new TransferReportListPage(items, totalCount));
    }
}
