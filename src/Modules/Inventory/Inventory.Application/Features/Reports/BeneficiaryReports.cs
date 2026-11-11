using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Application.Features.Categories;
using Inventory.Contracts;
using Inventory.Contracts.Reports;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Reports;

/// <summary>INV-FIX-4/H1: paging and a sane date range - none of this file's four report queries
/// had a validator before this session.</summary>
internal sealed class GetDistributionReportValidator : AbstractValidator<GetDistributionReportQuery>
{
    public GetDistributionReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
    }
}

internal sealed class GetBeneficiaryAssistanceReportValidator : AbstractValidator<GetBeneficiaryAssistanceReportQuery>
{
    public GetBeneficiaryAssistanceReportValidator()
    {
        RuleFor(q => q.FamilyId).NotEmpty();
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
    }
}

internal sealed class GetAidValueReportValidator : AbstractValidator<GetAidValueReportQuery>
{
    public GetAidValueReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
    }
}

/// <summary>FR-RPT-006. Confirmed distributions only, one row per line.</summary>
internal sealed class GetDistributionReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetDistributionReportQuery, DistributionReportListPage>
{
    public async Task<Result<DistributionReportListPage>> HandleAsync(GetDistributionReportQuery query, CancellationToken ct = default)
    {
        // INV-FIX-2/M1: SupplierId is NOT applied at the document level here (unlike the list
        // endpoints, where "does any line match" is the right question) - this report returns
        // one row per LINE, so the supplier filter has to narrow which lines come back, not just
        // which documents are eligible. Applied below, per line, via each line's own batch.
        // INV2-S4: a distribution is a Submitted Issue/Family stock entry; its lines are StockEntryItems.
        IQueryable<Domain.StockEntries.StockEntry> distributions = db.StockEntries.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .ApplyWarehouseFilter(query.WarehouseId)
            .Where(d => d.IsActive && d.Purpose == StockEntryPurpose.Family && d.Status == StockEntryStatus.Submitted);

        if (query.FromDate is { } fromDate)
        {
            distributions = distributions.Where(d => d.PostingDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            distributions = distributions.Where(d => d.PostingDate <= toDate);
        }

        if (query.FamilyId is { } beneficiaryId)
        {
            distributions = distributions.Where(d => d.FamilyId == beneficiaryId);
        }

        // Order on the raw joined tuple before the final Select - EF Core cannot translate an
        // OrderBy applied to a queryable already projected into a record (H17's own lesson,
        // CLAUDE.md).
        var joined = distributions
            .Join(db.StockEntryItems.AsNoTracking(), d => d.Id, i => i.EntryId, (d, i) => new { d, i })
            .Where(x => query.ProductId == null || x.i.ProductId == query.ProductId)
            .Join(db.ProductBatches.AsNoTracking(), x => x.i.BatchId!.Value, b => b.Id, (x, b) => new { x.d, x.i, b })
            .Where(x => query.SupplierId == null || x.b.SupplierId == query.SupplierId);

        int totalCount = await joined.CountAsync(ct);
        List<DistributionReportRow> items = await joined
            .OrderByDescending(x => x.d.Number).ThenBy(x => x.i.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(x => new DistributionReportRow(x.d.Id, x.d.Number, x.d.SourceWarehouseId!.Value, x.d.FamilyId!.Value, x.d.PostingDate, x.i.ProductId, x.i.Quantity, x.i.UnitOfMeasureId))
            .ToListAsync(ct);

        return Result.Success(new DistributionReportListPage(items, totalCount));
    }
}

/// <summary>FR-RPT-008. A single beneficiary's own history, date-bounded - the report-shaped
/// sibling of N7's <c>GetBeneficiaryDistributionHistoryQuery</c> (unbounded, no paging).</summary>
#pragma warning disable AMS0002 // Org-wide by design - a beneficiary's own history is read by
// beneficiary id, never narrowed by the caller's own kept warehouses, the same shape as N7's
// GetBeneficiaryDistributionHistoryHandler.
internal sealed class GetBeneficiaryAssistanceReportHandler(InventoryDbContext db) : IQueryHandler<GetBeneficiaryAssistanceReportQuery, BeneficiaryAssistanceListPage>
{
    public async Task<Result<BeneficiaryAssistanceListPage>> HandleAsync(GetBeneficiaryAssistanceReportQuery query, CancellationToken ct = default)
    {
        // INV-FIX-2/M1: SupplierId filters per LINE below, not the whole document - same
        // reasoning as GetDistributionReportHandler's own correction above.
        IQueryable<Domain.StockEntries.StockEntry> distributions = db.StockEntries.AsNoTracking()
            .Where(d => d.FamilyId == query.FamilyId && d.IsActive && d.Purpose == StockEntryPurpose.Family && d.Status == StockEntryStatus.Submitted)
            .ApplyWarehouseFilter(query.WarehouseId);

        if (query.FromDate is { } fromDate)
        {
            distributions = distributions.Where(d => d.PostingDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            distributions = distributions.Where(d => d.PostingDate <= toDate);
        }

        // Order on the raw joined tuple before the final Select - same reason as
        // GetDistributionReportHandler above.
        var joined = distributions
            .Join(db.StockEntryItems.AsNoTracking(), d => d.Id, i => i.EntryId, (d, i) => new { d, i })
            .Join(db.ProductBatches.AsNoTracking(), x => x.i.BatchId!.Value, b => b.Id, (x, b) => new { x.d, x.i, b })
            .Where(x => query.SupplierId == null || x.b.SupplierId == query.SupplierId);

        int totalCount = await joined.CountAsync(ct);
        List<BeneficiaryAssistanceRow> items = await joined
            .OrderByDescending(x => x.d.PostingDate).ThenBy(x => x.i.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(x => new BeneficiaryAssistanceRow(x.d.Id, x.d.Number, x.d.PostingDate, x.d.SourceWarehouseId!.Value, x.i.ProductId, x.i.Quantity, x.i.UnitOfMeasureId))
            .ToListAsync(ct);

        return Result.Success(new BeneficiaryAssistanceListPage(items, totalCount));
    }
}
#pragma warning restore AMS0002

/// <summary>FR-RPT-009. Valued and unvalued quantities reported separately per category
/// (FR-RCV-003) - a line whose batch carries no unit value contributes to
/// <see cref="AidValueRow.UnvaluedQuantity"/> only, never silently to zero value.</summary>
internal sealed class GetAidValueReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : IQueryHandler<GetAidValueReportQuery, AidValueListPage>
{
    public async Task<Result<AidValueListPage>> HandleAsync(GetAidValueReportQuery query, CancellationToken ct = default)
    {
        // INV2-S4: a distribution is a Submitted Issue/Family stock entry; its lines are StockEntryItems.
        IQueryable<Domain.StockEntries.StockEntry> distributions = db.StockEntries.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .ApplyWarehouseFilter(query.WarehouseId)
            .Where(d => d.IsActive && d.Purpose == StockEntryPurpose.Family && d.Status == StockEntryStatus.Submitted);

        if (query.FromDate is { } fromDate)
        {
            distributions = distributions.Where(d => d.PostingDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            distributions = distributions.Where(d => d.PostingDate <= toDate);
        }

        // Order the grouped queryable by g.Key before the final Select - same reason as
        // GetDistributionReportHandler above. The batch is already joined here, so supplierId
        // filters directly against x.b.SupplierId, same as GetCurrentStockReportHandler.
        // CAT: the filter takes sub-categories with it; rows still group by each product's own category.
        IReadOnlyList<Guid>? categoryIds = await CategoryTree.FilterIdsAsync(db, query.CategoryId, query.IncludeSubcategories, ct);
        var grouped = distributions
            .Join(db.StockEntryItems.AsNoTracking(), d => d.Id, i => i.EntryId, (d, i) => i)
            .Join(db.ProductBatches.AsNoTracking(), i => i.BatchId!.Value, b => b.Id, (i, b) => new { i, b })
            .Join(db.Products.AsNoTracking(), x => x.i.ProductId, p => p.Id, (x, p) => new { x.i, x.b, p.CategoryId })
            .Where(x => categoryIds == null || categoryIds.Contains(x.CategoryId))
            .Where(x => query.SupplierId == null || x.b.SupplierId == query.SupplierId)
            .GroupBy(x => x.CategoryId);

        int totalCount = await grouped.CountAsync(ct);
        List<AidValueRow> items = await grouped
            .OrderBy(g => g.Key)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(g => new AidValueRow(
                g.Key,
                g.Where(x => x.b.UnitValue != null).Sum(x => x.i.Quantity),
                g.Where(x => x.b.UnitValue != null).Sum(x => x.i.Quantity * x.b.UnitValue!.Value),
                g.Where(x => x.b.UnitValue == null).Sum(x => x.i.Quantity)))
            .ToListAsync(ct);

        return Result.Success(new AidValueListPage(items, totalCount));
    }
}
