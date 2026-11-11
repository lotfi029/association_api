using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Reports;
using Inventory.Domain.Enums;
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
        RuleFor(q => q.Reason).Must(s => CountReasonOf(s) is not null).When(q => q.Reason is not null)
            .WithMessage("'Reason' must be a valid adjustment reason.");
    }

    /// <summary>Review S4 K-6: the count's reasons, plus the old adjustment names (PhysicalCountDifference, DataEntryError);
    /// the values are equal (INV2 S1-5).</summary>
    public static CountReason? CountReasonOf(string? reason) =>
        EnumInput.TryParseDefined(reason, out AdjustmentReason old) ? (CountReason)(byte)old
        : EnumInput.TryParseDefined(reason, out CountReason parsed) ? parsed : null;
}

internal sealed class GetTransferReportValidator : AbstractValidator<GetTransferReportQuery>
{
    public GetTransferReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
        // INV2-S4: the old words (Dispatched, Received) and the entry's own (InTransit, Submitted) are both accepted.
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<TransferStatus>(s, out _) || EnumInput.TryParseDefined<StockEntryStatus>(s, out _))
            .When(q => q.Status is not null)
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
            .ApplyWarehouseFilter(query.WarehouseId, db.Warehouses, query.Kind)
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
            .Select(t => new StockMovementRow(t.Id, t.ProductId, t.WarehouseId, t.BatchId, t.Quantity, t.TransactionType.ToString(), t.TransactionDate, t.SourceDocumentType, t.SourceDocumentId, t.EmployeeId,
                db.ProductBatches.Where(b => b.Id == t.BatchId).Select(b => (Guid?)b.UnitOfMeasureId).FirstOrDefault()))
            .ToListAsync(ct);

        return Result.Success(new StockMovementListPage(items, totalCount));
    }
}

/// <summary>FR-RPT-010. INV2-S4 (P2, P5): the old adjustments are stock counts now - one row per Submitted (or other
/// status) count with its total difference and counted line count. A supplier narrows to counts whose ledger touched one
/// of that supplier's batches.</summary>
internal sealed class GetAdjustmentReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetAdjustmentReportQuery, AdjustmentReportListPage>
{
    public async Task<Result<AdjustmentReportListPage>> HandleAsync(GetAdjustmentReportQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.StockCounts.StockCount> counts = db.StockCounts.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .Where(c => c.IsActive)
            .ApplyWarehouseFilter(query.WarehouseId, db.Warehouses, query.Kind);

        if (query.SupplierId is { } supplierId)
        {
            counts = counts.Where(c => db.StockTransactions.Any(t => t.SourceDocumentType == StockEntryLedger.CountSourceDocumentType
                && t.SourceDocumentId == c.Id && db.ProductBatches.Any(b => b.Id == t.BatchId && b.SupplierId == supplierId)));
        }

        if (query.FromDate is { } fromDate)
        {
            counts = counts.Where(a => a.CountDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            counts = counts.Where(a => a.CountDate <= toDate);
        }

        if (query.Reason is not null && GetAdjustmentReportValidator.CountReasonOf(query.Reason) is { } reason)
        {
            counts = counts.Where(a => a.Reason == reason);
        }

        int totalCount = await counts.CountAsync(ct);
        var headers = await counts
            .OrderByDescending(a => a.Number).ThenBy(a => a.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(a => new { a.Id, a.Number, a.WarehouseId, a.CountDate, a.Reason, a.Status })
            .ToListAsync(ct);

        // INV-FIX-7/R11: totals for this page only (counted rows).
        Guid[] pageIds = [.. headers.Select(h => h.Id)];
        var totals = (await db.StockCountItems.AsNoTracking()
            .Where(i => pageIds.Contains(i.CountId) && i.CountedQuantity != null)
            .GroupBy(i => i.CountId)
            .Select(g => new { CountId = g.Key, TotalDifference = g.Sum(i => i.CountedQuantity!.Value - i.SystemQuantity), LineCount = g.Count() })
            .ToListAsync(ct))
            .ToDictionary(x => x.CountId, x => (x.TotalDifference, x.LineCount));

        List<AdjustmentReportRow> items = [.. headers.Select(h =>
        {
            (decimal TotalDifference, int LineCount) total = totals.GetValueOrDefault(h.Id);
            // Review S4 K-6 (P1): the old status word - a submitted count reads "Confirmed".
            string status = h.Status switch { StockCountStatus.Draft => "Draft", StockCountStatus.Submitted => "Confirmed", _ => "Cancelled" };
            return new AdjustmentReportRow(h.Id, h.Number, h.WarehouseId, h.CountDate, h.Reason.ToString(), status, total.TotalDifference, total.LineCount);
        })];

        return Result.Success(new AdjustmentReportListPage(items, totalCount));
    }
}

/// <summary>FR-RPT-011. INV2-S4: transfers are Transfer stock entries. In scope if either side is kept. The status reads the old
/// words (P1/P2: Dispatched = InTransit, Received = Submitted); the filter accepts both vocabularies.</summary>
internal sealed class GetTransferReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetTransferReportQuery, TransferReportListPage>
{
    public async Task<Result<TransferReportListPage>> HandleAsync(GetTransferReportQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.StockEntries.StockEntry> transfers = db.StockEntries.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .Where(t => t.IsActive && t.EntryType == StockEntryType.Transfer)
            .ApplyWarehouseFilter(query.WarehouseId, db.Warehouses, query.Kind);

        if (query.SupplierId is { } supplierId)
        {
            transfers = transfers.Where(t => db.StockEntryItems.Any(i => i.EntryId == t.Id
                && db.ProductBatches.Any(b => b.Id == i.BatchId && b.SupplierId == supplierId)));
        }

        // Review S4 K-2: a date filter matched the dispatch date, which a Draft never has.
        if (query.FromDate is { } fromDate)
        {
            transfers = transfers.Where(t => t.SubmittedAtUtc != null && t.PostingDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            transfers = transfers.Where(t => t.SubmittedAtUtc != null && t.PostingDate <= toDate);
        }

        if (query.SourceWarehouseId is { } sourceWarehouseId)
        {
            transfers = transfers.Where(t => t.SourceWarehouseId == sourceWarehouseId);
        }

        if (query.DestinationWarehouseId is { } destinationWarehouseId)
        {
            transfers = transfers.Where(t => t.TargetWarehouseId == destinationWarehouseId);
        }

        if (query.Status is not null && TransferStatusOf(query.Status) is { } status)
        {
            transfers = transfers.Where(t => t.Status == status);
        }

        int totalCount = await transfers.CountAsync(ct);
        var rows = await transfers
            .OrderByDescending(t => t.Number).ThenBy(t => t.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(t => new { t.Id, t.Number, t.SourceWarehouseId, t.TargetWarehouseId, t.Status, t.PostingDate, t.ReceivedOn, t.SubmittedAtUtc })
            .ToListAsync(ct);
        List<TransferReportRow> items = [.. rows.Select(t => new TransferReportRow(
            t.Id, t.Number, t.SourceWarehouseId!.Value, t.TargetWarehouseId!.Value, StockEntryLedger.LegacyTransferStatus(t.Status),
            t.SubmittedAtUtc == null ? null : t.PostingDate,
            t.Status == StockEntryStatus.Submitted ? t.ReceivedOn ?? t.PostingDate : null))];

        return Result.Success(new TransferReportListPage(items, totalCount));
    }

    /// <summary>Review S4 K-1: the old transfer words (names or numbers, any case) map first; then the entry's own names.</summary>
    private static StockEntryStatus? TransferStatusOf(string status)
    {
        if (EnumInput.TryParseDefined(status, out TransferStatus old))
        {
            return old switch
            {
                TransferStatus.Draft => StockEntryStatus.Draft,
                TransferStatus.Dispatched => StockEntryStatus.InTransit,
                TransferStatus.Received => StockEntryStatus.Submitted,
                _ => StockEntryStatus.Cancelled,
            };
        }

        return Enum.TryParse(status, ignoreCase: true, out StockEntryStatus parsed) && Enum.IsDefined(parsed) && !int.TryParse(status, out _) ? parsed : null;
    }
}
