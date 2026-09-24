using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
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

/// <summary>INV-FIX-4/H1/M4: paging, a sane date range, and an enum filter that must actually name
/// a defined member when supplied - none of this file's three report queries had a validator
/// before this session.</summary>
internal sealed class GetStockMovementReportValidator : AbstractValidator<GetStockMovementReportQuery>
{
    public GetStockMovementReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
        RuleFor(q => q.TransactionType).Must(s => EnumInput.TryParseDefined<StockTransactionType>(s, out _)).When(q => q.TransactionType is not null)
            .WithMessage("'Transaction Type' must be a valid transaction type.");
    }
}

internal sealed class GetAdjustmentReportValidator : AbstractValidator<GetAdjustmentReportQuery>
{
    public GetAdjustmentReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
        RuleFor(q => q.Reason).Must(s => EnumInput.TryParseDefined<AdjustmentReason>(s, out _)).When(q => q.Reason is not null)
            .WithMessage("'Reason' must be a valid adjustment reason.");
    }
}

internal sealed class GetTransferReportValidator : AbstractValidator<GetTransferReportQuery>
{
    public GetTransferReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<TransferStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid transfer status.");
    }
}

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

        // INV-FIX-4/B7: TransactionDate is a UTC-stamped instant (StockTransactionWriter's own
        // `now` parameter); a naive fromDate.ToDateTime(...) compares it against midnight UTC on
        // that calendar date, not midnight in Egypt local time where the caller's own "from this
        // day" actually means - the same 2-3 hour nightly gap LeaveCalendar/FIX-8 already fixed
        // for HR.
        if (query.FromDate is { } fromDate)
        {
            transactions = transactions.Where(t => t.TransactionDate >= OrganizationCalendar.LocalDayStartUtc(fromDate));
        }

        if (query.ToDate is { } toDate)
        {
            transactions = transactions.Where(t => t.TransactionDate < OrganizationCalendar.LocalDayStartUtc(toDate.AddDays(1)));
        }

        if (query.ProductId is { } productId)
        {
            transactions = transactions.Where(t => t.ProductId == productId);
        }

        if (query.TransactionType is not null && EnumInput.TryParseDefined(query.TransactionType, out StockTransactionType type))
        {
            transactions = transactions.Where(t => t.TransactionType == type);
        }

        int totalCount = await transactions.CountAsync(ct);
        List<StockMovementRow> items = await transactions
            .OrderByDescending(t => t.TransactionDate).ThenBy(t => t.Id)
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

        if (query.Reason is not null && EnumInput.TryParseDefined(query.Reason, out AdjustmentReason reason))
        {
            adjustments = adjustments.Where(a => a.Reason == reason);
        }

        int totalCount = await adjustments.CountAsync(ct);
        List<AdjustmentReportRow> items = await adjustments
            .OrderByDescending(a => a.AdjustmentNumber).ThenBy(a => a.Id)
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

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out TransferStatus status))
        {
            transfers = transfers.Where(t => t.Status == status);
        }

        int totalCount = await transfers.CountAsync(ct);
        List<TransferReportRow> items = await transfers
            .OrderByDescending(t => t.TransferNumber).ThenBy(t => t.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(t => new TransferReportRow(t.Id, t.TransferNumber, t.SourceWarehouseId, t.DestinationWarehouseId, t.Status.ToString(), t.DispatchDate, t.ReceiptDate))
            .ToListAsync(ct);

        return Result.Success(new TransferReportListPage(items, totalCount));
    }
}
