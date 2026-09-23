using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Transfers;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Transfers;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Transfers;

internal sealed class ReceiveTransferValidator : AbstractValidator<ReceiveTransferCommand>
{
    public ReceiveTransferValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleForEach(c => c.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.TransferItemId).NotEmpty();
            item.RuleFor(i => i.ReceivedQuantity).GreaterThanOrEqualTo(0);
        });
    }
}

/// <summary>Inventory.Transfers.Receive. FR-TRF-001/003/004: stock incremented at the
/// destination by the ACTUAL received quantity per line, batch identity preserved (the batch that
/// left is the batch that arrives). Where any line falls short of what was dispatched, a mandatory
/// <see cref="ReceiveTransferCommand.DiscrepancyReason"/> is required, and the shortfall is
/// recorded as a <c>Transit Loss</c> <see cref="StockAdjustment"/> against the SOURCE warehouse
/// for attribution.
/// <para>
/// <b>The Transit Loss adjustment moves no further stock at the source</b> - the source warehouse
/// already lost the full dispatched quantity at <see cref="DispatchTransferHandler"/>'s own
/// decrement; the goods that never arrived are already reflected as gone from both warehouses'
/// available stock. The synthetic adjustment's own line is created with equal system/counted
/// quantities (a genuine, zero-physical-effect record) purely so the loss is attributable
/// (FR-TRF-004's own word) through the normal adjustment history - the actual lost quantity is
/// named in the adjustment's own <c>ReasonText</c> instead of as a stock delta, since there is no
/// further stock delta to apply. Auto-confirmed immediately (a system-generated record, not a
/// human-authored Draft awaiting a second confirmer).
/// </para>
/// </summary>
internal sealed class ReceiveTransferHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ReceiveTransferCommand>
{
    public async Task<Result> HandleAsync(ReceiveTransferCommand command, CancellationToken ct = default)
    {
        StockTransfer? transfer = await db.StockTransfers.FirstOrDefaultAsync(t => t.Id == command.Id, ct);
        if (transfer is null)
        {
            return Result.Failure(TransferErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, transfer.DestinationWarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (transfer.Status != TransferStatus.Dispatched)
        {
            return Result.Failure(TransferErrors.NotDispatched);
        }

        List<StockTransferItem> items = await db.StockTransferItems.Where(i => i.TransferId == transfer.Id).ToListAsync(ct);

        // command.Items is null when the caller omits it entirely - the documented default path
        // (every line received at its full dispatched quantity, resolved below) - not a validation
        // failure, so it must not throw on the ToDictionary call itself.
        var requestedReceipts = (command.Items ?? []).ToDictionary(i => i.TransferItemId, i => i.ReceivedQuantity);

        List<(StockTransferItem Item, decimal ReceivedQuantity)> resolved = [];
        bool anyShortfall = false;
        foreach (StockTransferItem item in items)
        {
            decimal receivedQuantity = requestedReceipts.TryGetValue(item.Id, out decimal explicitQuantity) ? explicitQuantity : item.DispatchedQuantity;
            if (receivedQuantity > item.DispatchedQuantity)
            {
                return Result.Failure(TransferErrors.ReceivedQuantityExceedsDispatched);
            }

            if (receivedQuantity < item.DispatchedQuantity)
            {
                anyShortfall = true;
            }

            resolved.Add((item, receivedQuantity));
        }

        if (anyShortfall && string.IsNullOrWhiteSpace(command.DiscrepancyReason))
        {
            return Result.Failure(TransferErrors.DiscrepancyReasonRequired);
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);

        StockAdjustment? transitLoss = null;
        foreach ((StockTransferItem item, decimal receivedQuantity) in resolved)
        {
            item.RecordReceivedQuantity(receivedQuantity);

            if (receivedQuantity > 0)
            {
                await StockEngine.IncrementAsync(db, item.ProductId, transfer.DestinationWarehouseId, item.BatchId, receivedQuantity, ct);
                StockTransactionWriter.Record(
                    db, item.ProductId, transfer.DestinationWarehouseId, item.BatchId, receivedQuantity, StockTransactionType.Transfer,
                    now, nameof(StockTransfer), transfer.Id, employeeId);
            }

            decimal shortfall = item.DispatchedQuantity - receivedQuantity;
            if (shortfall > 0)
            {
                if (transitLoss is null)
                {
                    string adjustmentNumber = await DocumentNumbering.NextAsync(db, "adj_number_seq", "ADJ", 6, ct);
                    string reasonText = $"Transit loss on {transfer.TransferNumber}: {command.DiscrepancyReason}";
                    transitLoss = StockAdjustment.Create(adjustmentNumber, transfer.SourceWarehouseId, today, AdjustmentReason.TransitLoss, reasonText, employeeId);
                    db.StockAdjustments.Add(transitLoss);
                }

                decimal sourceQuantity = await db.Stock
                    .Where(s => s.ProductId == item.ProductId && s.WarehouseId == transfer.SourceWarehouseId && s.BatchId == item.BatchId)
                    .Select(s => s.Quantity)
                    .FirstOrDefaultAsync(ct);

                var lossItem = StockAdjustmentItem.Create(transitLoss.Id, item.ProductId, item.BatchId, sourceQuantity, sourceQuantity);
                db.StockAdjustmentItems.Add(lossItem);
            }
        }

        transitLoss?.Confirm(employeeId);
        transfer.Receive(today, employeeId, command.DiscrepancyReason);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
