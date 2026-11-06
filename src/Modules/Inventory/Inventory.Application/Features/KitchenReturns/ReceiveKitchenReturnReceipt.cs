using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.KitchenReturns;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.KitchenIssues;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.KitchenReturns;

internal sealed class ReceiveKitchenReturnReceiptValidator : AbstractValidator<ReceiveKitchenReturnReceiptCommand>
{
    public ReceiveKitchenReturnReceiptValidator()
    {
        RuleFor(c => c.ReceiptId).NotEmpty();
        RuleFor(c => c.DiscrepancyReason).MaximumLength(500);
        RuleForEach(c => c.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.ItemId).NotEmpty();
            item.RuleFor(i => i.ReceivedQty).GreaterThanOrEqualTo(0);
        });
    }
}

/// <summary>Inventory.KitchenReturns.Receive. An omitted item defaults to its own full
/// <c>ReturnedQty</c> (K6's own precedent). A shortfall requires a reason. Goods go back into the
/// SAME Inventory batch the return line named (D-KIT-18) via <see cref="StockEngine.IncrementAsync"/>,
/// ledger type <see cref="StockTransactionType.KitchenReturn"/>.</summary>
internal sealed class ReceiveKitchenReturnReceiptHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ReceiveKitchenReturnReceiptCommand>
{
    public async Task<Result> HandleAsync(ReceiveKitchenReturnReceiptCommand command, CancellationToken ct = default)
    {
        KitchenReturnReceipt? receipt = await db.KitchenReturnReceipts.FirstOrDefaultAsync(r => r.Id == command.ReceiptId, ct);
        if (receipt is null)
        {
            return Result.Failure(KitchenReturnReceiptErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, receipt.WarehouseId, InventoryPermissions.KitchenReturns.Receive, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (receipt.Status != KitchenReturnReceiptStatus.Pending)
        {
            return Result.Failure(KitchenReturnReceiptErrors.AlreadyReceived);
        }

        List<KitchenReturnReceiptItem> items = await db.KitchenReturnReceiptItems.Where(i => i.ReceiptId == receipt.Id).ToListAsync(ct);

        Dictionary<Guid, decimal> receivedByItemId = [];
        foreach (ReceiveKitchenReturnReceiptItemInput input in command.Items ?? [])
        {
            if (items.All(i => i.Id != input.ItemId))
            {
                return Result.Failure(KitchenReturnReceiptErrors.LineNotFound);
            }

            receivedByItemId[input.ItemId] = input.ReceivedQty;
        }

        bool hasShortfall = false;
        foreach (KitchenReturnReceiptItem item in items)
        {
            decimal receivedQty = receivedByItemId.TryGetValue(item.Id, out decimal explicitQty) ? explicitQty : item.ReturnedQty;
            if (receivedQty > item.ReturnedQty)
            {
                return Result.Failure(KitchenReturnReceiptErrors.ReceivedExceedsReturned);
            }

            hasShortfall |= receivedQty < item.ReturnedQty;
        }

        if (hasShortfall && string.IsNullOrWhiteSpace(command.DiscrepancyReason))
        {
            return Result.Failure(KitchenReturnReceiptErrors.ShortfallReasonRequired);
        }

        // LR-FIX-2 (D7): the toggle refuses while this receipt is Pending; a product made lendable earlier is refused here.
        if (await LendableStockGap.AnyLendableAsync(db, [.. items.Select(i => i.ProductId)], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        var employeeId = Guid.Parse(currentUser.UserId!);

        foreach (KitchenReturnReceiptItem item in items)
        {
            decimal receivedQty = receivedByItemId.TryGetValue(item.Id, out decimal explicitQty) ? explicitQty : item.ReturnedQty;
            item.Receive(receivedQty);

            if (receivedQty > 0)
            {
                await StockEngine.IncrementAsync(db, item.ProductId, receipt.WarehouseId, item.SourceBatchId, receivedQty, ct);

                StockTransactionWriter.Record(
                    db, item.ProductId, receipt.WarehouseId, item.SourceBatchId, receivedQty, StockTransactionType.KitchenReturn,
                    now, nameof(KitchenReturnReceipt), receipt.Id, employeeId);
            }
        }

        receipt.Receive(command.DiscrepancyReason);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
