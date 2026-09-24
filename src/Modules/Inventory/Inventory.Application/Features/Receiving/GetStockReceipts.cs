using BuildingBlocks;
using BuildingBlocks.Messaging;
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
            .ApplyWarehouseFilter(query.WarehouseId)
            .ApplySupplierFilter(query.SupplierId);

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out ReceiptStatus status))
        {
            receipts = receipts.Where(r => r.Status == status);
        }

        List<StockReceiptSummary> summaries = await receipts
            .OrderByDescending(r => r.ReceiptNumber).ThenBy(r => r.Id)
            .Select(r => new StockReceiptSummary(
                r.Id, r.ReceiptNumber, r.SupplierId, r.WarehouseId, r.ContributionKindId, r.ReceiptDate,
                r.ReferenceNumber, r.Status.ToString(), r.ReceivedByEmployeeId, r.Notes))
            .ToListAsync(ct);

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

        List<StockReceiptItemDetail> items = await db.StockReceiptItems
            .Where(i => i.ReceiptId == receipt.Id)
            .Select(i => new StockReceiptItemDetail(i.Id, i.ProductId, i.Quantity, i.BatchNumber, i.ExpiryDate, i.UnitValue, i.Notes))
            .ToListAsync(ct);

        return Result.Success(new StockReceiptDetail(
            receipt.Id, receipt.ReceiptNumber, receipt.SupplierId, receipt.WarehouseId, receipt.ContributionKindId, receipt.ReceiptDate,
            receipt.ReferenceNumber, receipt.Status.ToString(), receipt.ReceivedByEmployeeId, receipt.ConfirmedByEmployeeId,
            receipt.CancelledByEmployeeId, receipt.CancelReason, receipt.Notes, items));
    }
}
