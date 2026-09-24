using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Reports;
using Inventory.Domain.Enums;
using Inventory.Domain.Receiving;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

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
/// line.</summary>
internal sealed class GetSupplierHistoryReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetSupplierHistoryReportQuery, SupplierHistoryListPage>
{
    public async Task<Result<SupplierHistoryListPage>> HandleAsync(GetSupplierHistoryReportQuery query, CancellationToken ct = default)
    {
        IQueryable<StockReceipt> receipts = db.StockReceipts.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .ApplyWarehouseFilter(query.WarehouseId)
            .ApplySupplierFilter(query.SupplierId)
            .Where(r => r.Status == ReceiptStatus.Confirmed);

        if (query.SupplierType is not null && EnumInput.TryParseDefined(query.SupplierType, out SupplierType supplierType))
        {
            receipts = receipts.Where(r => db.Suppliers.Any(s => s.Id == r.SupplierId && s.SupplierType == supplierType));
        }

        if (query.FromDate is { } fromDate)
        {
            receipts = receipts.Where(r => r.ReceiptDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            receipts = receipts.Where(r => r.ReceiptDate <= toDate);
        }

        var joined = receipts.Join(db.StockReceiptItems.AsNoTracking(), r => r.Id, i => i.ReceiptId, (r, i) => new { r, i });

        int totalCount = await joined.CountAsync(ct);
        List<SupplierHistoryRow> items = await joined
            .OrderByDescending(x => x.r.ReceiptNumber).ThenBy(x => x.i.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(x => new SupplierHistoryRow(x.r.Id, x.r.ReceiptNumber, x.r.SupplierId, x.r.WarehouseId, x.r.ReceiptDate, x.i.ProductId, x.i.Quantity, x.i.UnitValue))
            .ToListAsync(ct);

        return Result.Success(new SupplierHistoryListPage(items, totalCount));
    }
}

/// <summary>FR-RPT-013. Master data, unscoped by warehouse (a catalogue link has no warehouse of
/// its own) - the same shape N3's own <c>GetSupplierProductsByProductQuery</c> already
/// uses.</summary>
internal sealed class GetSupplierCatalogueReportHandler(InventoryDbContext db) : IQueryHandler<GetSupplierCatalogueReportQuery, SupplierCatalogueListPage>
{
    public async Task<Result<SupplierCatalogueListPage>> HandleAsync(GetSupplierCatalogueReportQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Suppliers.SupplierProduct> catalogue = db.SupplierProducts.AsNoTracking();

        if (query.SupplierId is { } supplierId)
        {
            catalogue = catalogue.Where(c => c.SupplierId == supplierId);
        }

        if (query.ProductId is { } productId)
        {
            catalogue = catalogue.Where(c => c.ProductId == productId);
        }

        if (query.SupplierType is not null && EnumInput.TryParseDefined(query.SupplierType, out SupplierType supplierType))
        {
            catalogue = catalogue.Where(c => db.Suppliers.Any(s => s.Id == c.SupplierId && s.SupplierType == supplierType));
        }

        if (query.CategoryId is { } categoryId)
        {
            catalogue = catalogue.Where(c => db.Products.Any(p => p.Id == c.ProductId && p.CategoryId == categoryId));
        }

        int totalCount = await catalogue.CountAsync(ct);
        List<SupplierCatalogueRow> items = await catalogue
            .OrderBy(c => c.SupplierId).ThenBy(c => c.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(c => new SupplierCatalogueRow(c.SupplierId, c.ProductId, c.SupplierSku, c.IsPreferred, c.LastKnownUnitValue))
            .ToListAsync(ct);

        return Result.Success(new SupplierCatalogueListPage(items, totalCount));
    }
}
