using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Receiving;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Receiving;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Receiving;

/// <summary>INV-FIX-4/M4.</summary>
internal sealed class GetStockReceiptsValidator : AbstractValidator<GetStockReceiptsQuery>
{
    public GetStockReceiptsValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<ReceiptStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid receipt status.");
}

internal sealed class GetStockReceiptsHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetStockReceiptsQuery, IReadOnlyList<StockReceiptSummary>>
{
    public async Task<Result<IReadOnlyList<StockReceiptSummary>>> HandleAsync(GetStockReceiptsQuery query, CancellationToken ct = default)
    {
        IQueryable<StockReceipt> receipts = db.StockReceipts.ApplyWarehouseScope(warehouseContext)
            .ApplyWarehouseFilter(query.WarehouseId, db.Warehouses, query.Kind)
            .ApplySupplierFilter(query.SupplierId);

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out ReceiptStatus status))
        {
            receipts = receipts.Where(r => r.Status == status);
        }

        PagedList<StockReceiptSummary> summaries = await receipts
            .OrderByDescending(r => r.ReceiptNumber).ThenBy(r => r.Id)
            .Select(r => new StockReceiptSummary(
                r.Id, r.ReceiptNumber, r.SupplierId, r.WarehouseId, r.ContributionKindId, r.ReceiptDate,
                r.ReferenceNumber, r.Status.ToString(), r.ReceivedByEmployeeId, r.Notes, r.PurchaseOrderId))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<StockReceiptSummary>>(summaries);
    }
}

internal sealed class GetStockReceiptHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetStockReceiptQuery, StockReceiptDetail>
{
    public async Task<Result<StockReceiptDetail>> HandleAsync(GetStockReceiptQuery query, CancellationToken ct = default)
    {
        StockReceipt? receipt = await db.StockReceipts.FirstOrDefaultAsync(r => r.Id == query.Id, ct);
        if (receipt is null)
        {
            return Result.Failure<StockReceiptDetail>(ReceivingErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, receipt.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<StockReceiptDetail>(scope.Error);
        }

        // INV-FIX-7/R6: the line's own ExpiryDate is never derive-and-stored any more (see
        // StockReceiptItems.AddStockReceiptItemHandler's own doc comment) - a Draft line relying
        // on the product's shelf life instead of a typed expiry would otherwise show null here.
        // The would-be expiry is computed for display only, from the raw joined shape (not inside
        // the EF query itself - DateOnly arithmetic composed into a translated Select is exactly
        // the class of query-translation risk this codebase's own CLAUDE.md already warns about,
        // H17/N9), and is never written back to the row.
        var rawItems = await db.StockReceiptItems
            .Where(i => i.ReceiptId == receipt.Id)
            .Join(db.Products, i => i.ProductId, p => p.Id, (i, p) => new
            {
                i.Id,
                i.ProductId,
                i.Quantity,
                i.BatchNumber,
                i.ExpiryDate,
                i.UnitValue,
                i.Notes,
                i.SerialNumbers,
                p.ShelfLifeDays,
            })
            .ToListAsync(ct);

        List<StockReceiptItemDetail> items = [.. rawItems.Select(x => new StockReceiptItemDetail(
            x.Id, x.ProductId, x.Quantity, x.BatchNumber,
            x.ExpiryDate ?? (x.BatchNumber is not null && x.ShelfLifeDays is { } days ? receipt.ReceiptDate.AddDays(days) : (DateOnly?)null),
            x.UnitValue, x.Notes, x.SerialNumbers))];

        return Result.Success(new StockReceiptDetail(
            receipt.Id, receipt.ReceiptNumber, receipt.SupplierId, receipt.WarehouseId, receipt.ContributionKindId, receipt.ReceiptDate,
            receipt.ReferenceNumber, receipt.Status.ToString(), receipt.ReceivedByEmployeeId, receipt.ConfirmedByEmployeeId,
            receipt.CancelledByEmployeeId, receipt.CancelReason, receipt.Notes, items, receipt.PurchaseOrderId, receipt.SeasonId));
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetStockReceiptsPagingValidator : AbstractValidator<GetStockReceiptsQuery>
{
    public GetStockReceiptsPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
