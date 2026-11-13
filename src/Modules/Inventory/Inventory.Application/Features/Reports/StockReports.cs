using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Application.Features.Categories;
using Inventory.Contracts;
using Inventory.Contracts.Reports;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Reports;

/// <summary>INV-FIX-4/H1. None of this file's four report queries had a validator before this
/// session - a negative <c>Page</c> or an unbounded <c>PageSize</c> reached <c>Skip</c>/<c>Take</c>
/// directly.</summary>
internal sealed class GetCurrentStockReportValidator : AbstractValidator<GetCurrentStockReportQuery>
{
    public GetCurrentStockReportValidator() => this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
}

internal sealed class GetLowStockReportValidator : AbstractValidator<GetLowStockReportQuery>
{
    public GetLowStockReportValidator() => this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
}

/// <summary>INV-FIX-4/M3: <c>DaysAhead</c>, like the <c>ExpiryWarningDays</c> setting it mirrors,
/// is capped at 3650 (10 years) - unbounded, a caller could ask for a horizon so far out that the
/// query effectively returns every batch in the system, defeating the report's own purpose.</summary>
internal sealed class GetExpiringStockReportValidator : AbstractValidator<GetExpiringStockReportQuery>
{
    public GetExpiringStockReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        RuleFor(q => q.DaysAhead).InclusiveBetween(0, 3650).When(q => q.DaysAhead is not null);
    }
}

/// <summary>FR-RPT-001. <c>ApplyWarehouseScope</c> narrows first, an explicit filter narrows
/// further within it (plan §2.7's convention, N2's own established shape).</summary>
internal sealed class GetCurrentStockReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetCurrentStockReportQuery, CurrentStockListPage>
{
    public async Task<Result<CurrentStockListPage>> HandleAsync(GetCurrentStockReportQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Stock.Stock> stock = db.Stock.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .ApplyWarehouseFilter(query.WarehouseId, db.Warehouses, query.Kind);

        if (query.ProductId is { } productId)
        {
            stock = stock.Where(s => s.ProductId == productId);
        }

        if (!query.IncludeZero)
        {
            stock = stock.Where(s => s.Quantity > 0);
        }

        // H17's own lesson (CLAUDE.md): order the raw joined tuple BEFORE the final Select, never
        // a property read back off an already-projected record - EF Core cannot translate the
        // latter and this was found only by calling the endpoint, not by a clean build. The batch
        // is already joined here, so supplierId filters directly against x.b.SupplierId rather
        // than through the ApplySupplierFilter extension (which exists for callers with no batch
        // already in scope).
        // CAT: a category filter takes its sub-categories with it unless the caller turns that off.
        IReadOnlyList<Guid>? categoryIds = await CategoryTree.FilterIdsAsync(db, query.CategoryId, query.IncludeSubcategories, ct);
        int totalCount = await stock
            .Join(db.ProductBatches.AsNoTracking(), s => s.BatchId, b => b.Id, (s, b) => new { s, b })
            .Where(x => categoryIds == null || db.Products.Any(p => p.Id == x.s.ProductId && categoryIds.Contains(p.CategoryId)))
            .Where(x => query.SupplierId == null || x.b.SupplierId == query.SupplierId)
            .CountAsync(ct);

        List<CurrentStockRow> items = await stock
            .Join(db.ProductBatches.AsNoTracking(), s => s.BatchId, b => b.Id, (s, b) => new { s, b })
            .Where(x => categoryIds == null || db.Products.Any(p => p.Id == x.s.ProductId && categoryIds.Contains(p.CategoryId)))
            .Where(x => query.SupplierId == null || x.b.SupplierId == query.SupplierId)
            .OrderBy(x => x.s.ProductId).ThenBy(x => x.s.WarehouseId).ThenBy(x => x.s.BatchId)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(x => new CurrentStockRow(x.s.ProductId, x.s.WarehouseId, x.s.BatchId, x.b.BatchNumber, x.b.ExpiryDate, x.s.Quantity, x.b.SupplierId, x.b.UnitValue, x.b.UnitOfMeasureId))
            .ToListAsync(ct);

        return Result.Success(new CurrentStockListPage(items, totalCount));
    }
}

/// <summary>FR-RPT-003. Only rows currently below their own minimum - the same comparison
/// <c>LowStockJob</c> makes, read-only here.</summary>
internal sealed class GetLowStockReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : IQueryHandler<GetLowStockReportQuery, LowStockListPage>
{
    public async Task<Result<LowStockListPage>> HandleAsync(GetLowStockReportQuery query, CancellationToken ct = default)
    {
        // ProductStockLevel has no ApplyWarehouseScope overload (it isn't one of the seven
        // warehouse-scoped entities, N2's own list) - scoped here the same way that extension
        // scopes Stock itself, and db.Stock is read through the real ApplyWarehouseScope call
        // below so the two stay in lockstep rather than drifting into two different scope checks.
        IQueryable<Domain.Products.ProductStockLevel> levels = db.ProductStockLevels.AsNoTracking();
        if (!warehouseContext.HasAllWarehouses)
        {
            levels = levels.Where(l => warehouseContext.ScopedWarehouseIds.Contains(l.WarehouseId));
        }

        if (query.WarehouseId is { } warehouseId)
        {
            levels = levels.Where(l => l.WarehouseId == warehouseId);
        }

        // KS-A1 (S3): main warehouses by default.
        if (WarehouseScopeExtensions.KindIds(query.WarehouseId, query.Kind, db.Warehouses) is { } kindIds)
        {
            levels = levels.Where(l => kindIds.Contains(l.WarehouseId));
        }

        // No SupplierId filter - see GetLowStockReportQuery's own doc comment (no batch, no
        // supplier reference).
        if (await CategoryTree.FilterIdsAsync(db, query.CategoryId, query.IncludeSubcategories, ct) is { } categoryIds)
        {
            levels = levels.Where(l => db.Products.Any(p => p.Id == l.ProductId && categoryIds.Contains(p.CategoryId)));
        }

        // Materialized here, then filtered/ordered/paged in memory - the result set (products
        // currently below their own minimum) is inherently small, and H17's own lesson (CLAUDE.md)
        // is that EF Core cannot reliably translate a Where/OrderBy applied to a queryable already
        // projected into a user-defined record; found only by calling the endpoint, not a clean
        // build, the exact same way H17's own bug was.
        // UOM: the minimum is in the product's default unit.
        IQueryable<Domain.Stock.Stock> scopedStock = db.Stock.ApplyWarehouseScope(warehouseContext).InDefaultUnit(db);
        List<LowStockRow> all = await levels
            .Select(l => new LowStockRow(
                l.ProductId, l.WarehouseId,
                scopedStock.Where(s => s.ProductId == l.ProductId && s.WarehouseId == l.WarehouseId).Sum(s => (decimal?)s.Quantity) ?? 0,
                l.MinimumQuantity))
            .ToListAsync(ct);

        List<LowStockRow> below = [.. all.Where(r => r.CurrentQuantity < r.MinimumQuantity).OrderBy(r => r.ProductId).ThenBy(r => r.WarehouseId)];
        List<LowStockRow> items = [.. below.Skip(query.Page * query.PageSize).Take(query.PageSize)];

        return Result.Success(new LowStockListPage(items, below.Count));
    }
}

/// <summary>FR-RPT-004. Only batches that still carry real stock somewhere - the same shape
/// <c>ExpiryAlertJob</c> uses.</summary>
internal sealed class GetExpiringStockReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider)
    : IQueryHandler<GetExpiringStockReportQuery, ExpiringStockListPage>
{
    public async Task<Result<ExpiringStockListPage>> HandleAsync(GetExpiringStockReportQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly horizon = today.AddDays(query.DaysAhead ?? 30);

        IQueryable<Domain.Stock.Stock> stock = db.Stock.ApplyWarehouseScope(warehouseContext).AsNoTracking().Where(s => s.Quantity > 0)
            .ApplyWarehouseFilter(query.WarehouseId, db.Warehouses, query.Kind);

        var joined = stock
            .Join(db.ProductBatches.AsNoTracking().Where(b => b.ExpiryDate != null && b.ExpiryDate <= horizon), s => s.BatchId, b => b.Id, (s, b) => new { s, b })
            .Where(x => query.SupplierId == null || x.b.SupplierId == query.SupplierId);

        int totalCount = await joined.CountAsync(ct);
        // INV-FIX-7/R14: (ExpiryDate, BatchId) is not a unique ordering key on its own - the same
        // batch can sit in more than one warehouse (two Stock rows joined to the identical
        // ProductBatch row), which gave two joined rows an identical sort key and made paging
        // over them non-deterministic (a row could be skipped or repeated across pages).
        List<ExpiringStockRow> items = await joined
            .OrderBy(x => x.b.ExpiryDate).ThenBy(x => x.b.Id).ThenBy(x => x.s.WarehouseId)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(x => new ExpiringStockRow(x.b.Id, x.s.ProductId, x.s.WarehouseId, x.b.BatchNumber, x.b.ExpiryDate!.Value, x.s.Quantity, x.b.UnitOfMeasureId))
            .ToListAsync(ct);

        return Result.Success(new ExpiringStockListPage(items, totalCount));
    }
}

/// <summary>FR-RPT-012. A batch's complete transaction history, unscoped by warehouse
/// deliberately - traceability spans every warehouse a batch ever moved through (the same
/// reasoning as N7's beneficiary history).</summary>
#pragma warning disable AMS0002 // Org-wide by design (see the class doc comment) - a batch trace
// is read by batch id, never narrowed by the caller's own kept warehouses; the same shape as
// GetBeneficiaryDistributionHistoryHandler (N7).
internal sealed class GetBatchTraceabilityReportHandler(InventoryDbContext db) : IQueryHandler<GetBatchTraceabilityReportQuery, BatchTraceReport>
{
    public async Task<Result<BatchTraceReport>> HandleAsync(GetBatchTraceabilityReportQuery query, CancellationToken ct = default)
    {
        Domain.Batches.ProductBatch? batch = null;
        if (query.BatchId is { } batchId)
        {
            batch = await db.ProductBatches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == batchId, ct);
        }
        else if (query.ProductId is { } productId && query.BatchNumber is not null)
        {
            // RVF-LOW (A9): a number is a lookup only when it names exactly one batch - never an arbitrary pick.
            if (query.BatchNumber == Domain.Batches.ProductBatch.UntrackedBatchNumber)
            {
                return Result.Failure<BatchTraceReport>(Domain.Errors.BatchErrors.UntrackedNumber);
            }

            List<Domain.Batches.ProductBatch> matches = await db.ProductBatches.AsNoTracking()
                .Where(b => b.ProductId == productId && b.BatchNumber == query.BatchNumber).Take(50).ToListAsync(ct);
            if (matches.Count > 1)
            {
                return Result.Failure<BatchTraceReport>(Domain.Errors.BatchErrors.AmbiguousNumber(matches.Count));
            }

            batch = matches.SingleOrDefault();
        }

        if (batch is null)
        {
            return Result.Failure<BatchTraceReport>(Domain.Errors.BatchErrors.NotFound);
        }

        PagedList<BatchTraceRow> transactions = await db.StockTransactions.AsNoTracking()
            .Where(t => t.BatchId == batch.Id)
            .OrderBy(t => t.TransactionDate).ThenBy(t => t.Id)
            .Select(t => new BatchTraceRow(t.TransactionDate, t.TransactionType.ToString(), t.WarehouseId, t.Quantity, t.SourceDocumentType, t.SourceDocumentId, t.EmployeeId))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6 (INV-F7): optional paging - absent means the whole trace

        return Result.Success(new BatchTraceReport(batch.Id, batch.ProductId, batch.BatchNumber, batch.ExpiryDate, transactions, batch.UnitOfMeasureId));
    }
}
#pragma warning restore AMS0002

/// <summary>RV6 (INV-F7, review decision 5): optional page/pageSize on the trace rows - absent means every row.</summary>
internal sealed class GetBatchTraceabilityReportPagingValidator : AbstractValidator<GetBatchTraceabilityReportQuery>
{
    public GetBatchTraceabilityReportPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
