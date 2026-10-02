using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.KitchenReturns;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.KitchenIssues;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.KitchenReturns;

internal sealed class GetKitchenReturnReceiptsValidator : AbstractValidator<GetKitchenReturnReceiptsQuery>
{
    public GetKitchenReturnReceiptsValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<KitchenReturnReceiptStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid kitchen return receipt status.");
}

internal sealed class GetKitchenReturnReceiptsHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetKitchenReturnReceiptsQuery, IReadOnlyList<KitchenReturnReceiptSummary>>
{
    public async Task<Result<IReadOnlyList<KitchenReturnReceiptSummary>>> HandleAsync(GetKitchenReturnReceiptsQuery query, CancellationToken ct = default)
    {
        IQueryable<KitchenReturnReceipt> receipts = db.KitchenReturnReceipts.ApplyWarehouseScope(warehouseContext);

        if (query.WarehouseId is { } warehouseId)
        {
            receipts = receipts.Where(r => r.WarehouseId == warehouseId);
        }

        if (query.KitchenId is { } kitchenId)
        {
            receipts = receipts.Where(r => r.KitchenId == kitchenId);
        }

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out KitchenReturnReceiptStatus status))
        {
            receipts = receipts.Where(r => r.Status == status);
        }

        PagedList<KitchenReturnReceiptSummary> summaries = await receipts
            .OrderByDescending(r => r.Number).ThenBy(r => r.Id)
            .Select(r => new KitchenReturnReceiptSummary(r.Id, r.Number, r.WarehouseId, r.KitchenId, r.SourceReturnNumber, r.Status.ToString()))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<KitchenReturnReceiptSummary>>(summaries);
    }
}

internal sealed class GetKitchenReturnReceiptHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetKitchenReturnReceiptQuery, KitchenReturnReceiptDetail>
{
    public async Task<Result<KitchenReturnReceiptDetail>> HandleAsync(GetKitchenReturnReceiptQuery query, CancellationToken ct = default)
    {
        KitchenReturnReceipt? receipt = await db.KitchenReturnReceipts.FirstOrDefaultAsync(r => r.Id == query.Id, ct);
        if (receipt is null)
        {
            return Result.Failure<KitchenReturnReceiptDetail>(KitchenReturnReceiptErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, receipt.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<KitchenReturnReceiptDetail>(scope.Error);
        }

        List<KitchenReturnReceiptItemDetail> items = await db.KitchenReturnReceiptItems
            .Where(i => i.ReceiptId == receipt.Id)
            .Select(i => new KitchenReturnReceiptItemDetail(i.Id, i.ProductId, i.SourceBatchId, i.ReturnedQty, i.ReceivedQty))
            .ToListAsync(ct);

        return Result.Success(new KitchenReturnReceiptDetail(
            receipt.Id, receipt.Number, receipt.WarehouseId, receipt.KitchenId, receipt.SourceReturnNumber, receipt.Status.ToString(),
            receipt.DiscrepancyReason, items));
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetKitchenReturnReceiptsPagingValidator : AbstractValidator<GetKitchenReturnReceiptsQuery>
{
    public GetKitchenReturnReceiptsPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
