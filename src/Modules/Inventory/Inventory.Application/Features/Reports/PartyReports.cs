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
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Reports;

/// <summary>INV-FIX-4/H1/M4: paging, a sane date range, and a <c>SupplierType</c> that must
/// actually name a defined member when supplied - none of this file's two report queries had a
/// validator before this session.</summary>
internal sealed class GetSupplierHistoryReportValidator : AbstractValidator<GetSupplierHistoryReportQuery>
{
    public GetSupplierHistoryReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
        RuleFor(q => q.SupplierType).Must(s => EnumInput.TryParseDefined<SupplierType>(s, out _)).When(q => q.SupplierType is not null)
            .WithMessage("'Supplier Type' must be a valid supplier type.");
    }
}

internal sealed class GetSupplierCatalogueReportValidator : AbstractValidator<GetSupplierCatalogueReportQuery>
{
    public GetSupplierCatalogueReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        RuleFor(q => q.SupplierType).Must(s => EnumInput.TryParseDefined<SupplierType>(s, out _)).When(q => q.SupplierType is not null)
            .WithMessage("'Supplier Type' must be a valid supplier type.");
    }
}

/// <summary>FR-RPT-005. "What was actually delivered" - Confirmed receipts only, one row per
/// line.
/// <para>
/// <b>split-sup-ben Phase 3:</b> the <c>SupplierType</c> filter used to join Inventory's own
/// <c>db.Suppliers</c> directly; Supplier now lives in its own module/schema, so this resolves the
/// matching ids through <see cref="ISupplierDirectory.GetIdsByTypeAsync"/> first and filters on
/// the resolved id list instead.
/// </para>
/// </summary>
internal sealed class GetSupplierHistoryReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ISupplierDirectory supplierDirectory)
    : IQueryHandler<GetSupplierHistoryReportQuery, SupplierHistoryListPage>
{
    public async Task<Result<SupplierHistoryListPage>> HandleAsync(GetSupplierHistoryReportQuery query, CancellationToken ct = default)
    {
        // INV2-S4: a receipt is a Submitted Donation/Purchase stock entry.
        IQueryable<Domain.StockEntries.StockEntry> receipts = db.StockEntries.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .Where(r => r.IsActive && r.Status == StockEntryStatus.Submitted
                && (r.Purpose == StockEntryPurpose.Donation || r.Purpose == StockEntryPurpose.Purchase))
            .ApplyWarehouseFilter(query.WarehouseId, db.Warehouses, query.Kind);

        if (query.SupplierId is { } supplierId)
        {
            receipts = receipts.Where(r => r.SupplierId == supplierId);
        }

        if (query.SupplierType is not null)
        {
            IReadOnlyList<Guid> matchingSupplierIds = await supplierDirectory.GetIdsByTypeAsync(query.SupplierType, ct);
            receipts = receipts.Where(r => r.SupplierId != null && matchingSupplierIds.Contains(r.SupplierId.Value));
        }

        if (query.FromDate is { } fromDate)
        {
            receipts = receipts.Where(r => r.PostingDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            receipts = receipts.Where(r => r.PostingDate <= toDate);
        }

        var joined = receipts.Join(db.StockEntryItems.AsNoTracking(), r => r.Id, i => i.EntryId, (r, i) => new { r, i });

        int totalCount = await joined.CountAsync(ct);
        List<SupplierHistoryRow> items = await joined
            .OrderByDescending(x => x.r.Number).ThenBy(x => x.i.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(x => new SupplierHistoryRow(x.r.Id, x.r.Number, x.r.SupplierId!.Value, x.r.TargetWarehouseId!.Value, x.r.PostingDate, x.i.ProductId, x.i.Quantity, x.i.UnitValue, x.i.UnitOfMeasureId))
            .ToListAsync(ct);

        return Result.Success(new SupplierHistoryListPage(items, totalCount));
    }
}

/// <summary>FR-RPT-013. Master data, unscoped by warehouse (a catalogue link has no warehouse of
/// its own).
/// <para>
/// <b>split-sup-ben Phase 3:</b> the underlying query moved whole to
/// <c>Suppliers.Infrastructure.SupplierCatalogue</c> (<see cref="ISupplierCatalogue"/>) - this
/// handler is now a thin wrapper that resolves its own <c>CategoryId</c> filter (a join against
/// Inventory's own <c>Products</c>, which Suppliers cannot query) into a product-id list BEFORE
/// calling the contract. The report route itself does not move (plan §6).
/// </para>
/// </summary>
internal sealed class GetSupplierCatalogueReportHandler(InventoryDbContext db, ISupplierCatalogue supplierCatalogue)
    : IQueryHandler<GetSupplierCatalogueReportQuery, SupplierCatalogueListPage>
{
    public async Task<Result<SupplierCatalogueListPage>> HandleAsync(GetSupplierCatalogueReportQuery query, CancellationToken ct = default)
    {
        IReadOnlyCollection<Guid>? productIds = null;
        if (await CategoryTree.FilterIdsAsync(db, query.CategoryId, query.IncludeSubcategories, ct) is { } categoryIds)
        {
            productIds = await db.Products.AsNoTracking().Where(p => categoryIds.Contains(p.CategoryId)).Select(p => p.Id).ToListAsync(ct);
        }

        // A ProductId filter narrows further within whatever CategoryId already resolved to -
        // never widens it back out.
        if (query.ProductId is { } productId)
        {
            productIds = productIds is null ? [productId] : [.. productIds.Where(id => id == productId)];
        }

        (IReadOnlyList<SupplierCatalogueEntry> rows, int totalCount) = await supplierCatalogue.GetPageAsync(
            query.SupplierId, query.SupplierType, productIds, query.Page, query.PageSize, ct);

        List<SupplierCatalogueRow> items = [.. rows.Select(r => new SupplierCatalogueRow(r.SupplierId, r.ProductId, r.SupplierSku, r.IsPreferred, r.LastKnownUnitValue))];

        return Result.Success(new SupplierCatalogueListPage(items, totalCount));
    }
}
