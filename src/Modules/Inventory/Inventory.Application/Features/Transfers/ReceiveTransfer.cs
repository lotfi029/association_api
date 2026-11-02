using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Application.Features.Products;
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

        // INV-FIX-7/low: a JSON array can carry a literal null element ("items": [null]) even
        // when the array itself is present - every rule below assumes a non-null item, so this
        // guard runs first and rejects that shape with a clean 400 rather than letting a later
        // property-selector or Select dereference a null and throw a NullReferenceException.
        RuleFor(c => c.Items)
            .Must(items => items is null || items.All(i => i is not null))
            .WithMessage("Items must not contain a null entry.");

        RuleForEach(c => c.Items).Where(i => i is not null).ChildRules(item =>
        {
            item.RuleFor(i => i.TransferItemId).NotEmpty();
            item.RuleFor(i => i.ReceivedQuantity).GreaterThanOrEqualTo(0);
        });

        // INV-FIX-4/H4: a duplicate TransferItemId would let a second entry's ReceivedQuantity
        // silently overwrite the first's in the handler's own ToDictionary call - rejected here
        // instead of surfacing as a confusing "one of your two lines was ignored".
        RuleFor(c => c.Items)
            .Must(items => items is null || items.Where(i => i is not null).Select(i => i!.TransferItemId).Distinct().Count() == items.Count(i => i is not null))
            .WithMessage("Items must not repeat the same TransferItemId.");

        RuleFor(c => c.DiscrepancyReason).MaximumLength(450);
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
/// available stock. <b>INV-FIX-3/H3:</b> each synthetic line is created with
/// <c>SystemQuantity = shortfall, CountedQuantity = 0</c> - not the equal-quantities,
/// zero-physical-effect shape this handler used before - so the adjustment's own difference
/// (<c>Counted - System</c>) names the exact lost quantity directly, and shows up as such on the
/// adjustment report (FR-TRF-004's own word "attributable"). This still moves no stock: nothing
/// calls <see cref="StockEngine"/> for this line, and <c>transitLoss.Confirm(...)</c> below is a
/// plain domain state change, not <c>ConfirmAdjustmentHandler</c>'s own stock-applying code path -
/// these are snapshot/loss values, not a real physical count. Auto-confirmed immediately (a
/// system-generated record, not a human-authored Draft awaiting a second confirmer).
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

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, transfer.DestinationWarehouseId, InventoryPermissions.Transfers.Receive, ct);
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

        // INV-FIX-4/H4: a TransferItemId naming a line that doesn't belong to this transfer used
        // to be silently ignored by the dictionary lookup below - rejected up front instead.
        HashSet<Guid> realItemIds = [.. items.Select(i => i.Id)];
        if (requestedReceipts.Keys.Any(id => !realItemIds.Contains(id)))
        {
            return Result.Failure(TransferErrors.UnknownItem);
        }

        List<(StockTransferItem Item, decimal ReceivedQuantity)> resolved = [];
        bool anyShortfall = false;
        foreach (StockTransferItem item in items)
        {
            decimal receivedQuantity = requestedReceipts.TryGetValue(item.Id, out decimal explicitQuantity) ? explicitQuantity : item.DispatchedQuantity;
            if (receivedQuantity > item.DispatchedQuantity)
            {
                return Result.Failure(TransferErrors.ReceivedQuantityExceedsDispatched);
            }

            // RV3 (INV-F5): FR-UOM-002 on the received quantity (4.5 of 5 cartons).
            if (!await QuantityRules.IsAllowedAsync(db, item.ProductId, receivedQuantity, ct))
            {
                return Result.Failure(TransferErrors.QuantityMustBeInteger);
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
        DateTimeOffset utcNow = timeProvider.GetUtcNow();
        DateTime now = utcNow.UtcDateTime;
        DateOnly today = OrganizationCalendar.ToLocalDate(utcNow);

        foreach ((StockTransferItem item, decimal receivedQuantity) in resolved)
        {
            Result recordReceivedQuantityResult = item.RecordReceivedQuantity(receivedQuantity);
            if (recordReceivedQuantityResult.IsFailure)
            {
                return recordReceivedQuantityResult.Error;
            }


            if (receivedQuantity > 0)
            {
                await StockEngine.IncrementAsync(db, item.ProductId, transfer.DestinationWarehouseId, item.BatchId, receivedQuantity, ct);
                StockTransactionWriter.Record(
                    db, item.ProductId, transfer.DestinationWarehouseId, item.BatchId, receivedQuantity, StockTransactionType.Transfer,
                    now, nameof(StockTransfer), transfer.Id, employeeId);
            }
        }

        // INV-FIX-3/H3: SystemQuantity = shortfall, CountedQuantity = 0 - the difference the
        // adjustment report reads (Counted - System) is then exactly -shortfall, naming the lost
        // quantity directly, rather than the previous equal-quantities shape whose difference was
        // always zero. No StockEngine call anywhere in this method for these lines - see this
        // handler's own doc comment.
        List<(StockTransferItem Item, decimal Shortfall)> shortfalls = [.. resolved
            .Select(r => (r.Item, Shortfall: r.Item.DispatchedQuantity - r.ReceivedQuantity))
            .Where(x => x.Shortfall > 0)];

        StockAdjustment? transitLoss = null;
        if (shortfalls.Count > 0)
        {
            string adjustmentNumber = await DocumentNumbering.NextAsync(db, "adj_number_seq", "ADJ", 6, ct);
            string reasonText = BuildTransitLossReasonText(transfer.TransferNumber, command.DiscrepancyReason!, shortfalls);
            Result<StockAdjustment> transitLossResult = StockAdjustment.Create(adjustmentNumber, transfer.SourceWarehouseId, today, AdjustmentReason.TransitLoss, reasonText, employeeId).AddTo(db.StockAdjustments);
            if (transitLossResult.IsFailure)
            {
                return transitLossResult.Error;
            }

            transitLoss = transitLossResult.Value!;

            foreach ((StockTransferItem item, decimal shortfall) in shortfalls)
            {
                Result<StockAdjustmentItem> lossItemResult = StockAdjustmentItem.Create(transitLoss.Id, item.ProductId, item.BatchId, shortfall, 0m).AddTo(db.StockAdjustmentItems);
                if (lossItemResult.IsFailure)
                {
                    return lossItemResult.Error;
                }
            }
        }

        if (transitLoss is not null)
        {
            Result confirmResult = transitLoss.Confirm(employeeId);
            if (confirmResult.IsFailure)
            {
                return confirmResult.Error;
            }
        }

        Result receiveResult = transfer.Receive(today, employeeId, command.DiscrepancyReason);
        if (receiveResult.IsFailure)
        {
            return receiveResult.Error;
        }


        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>INV-FIX-3/H3. Names every product's own shortfall, not just the transfer number -
    /// truncated so it never exceeds 500 characters (the resx-and-validator 450 cap on the
    /// caller-supplied <see cref="ReceiveTransferCommand.DiscrepancyReason"/> itself lands in
    /// Phase 4; this is a defensive bound on the composed text, not that cap).</summary>
    private static string BuildTransitLossReasonText(string transferNumber, string discrepancyReason, List<(StockTransferItem Item, decimal Shortfall)> shortfalls)
    {
        // INV-FIX-7/low: the invariant culture, not the request culture - this text is STORED
        // (Adjustment.ReasonText), and an Arabic request culture's own decimal formatting (a
        // different separator, or digit shapes) has no business leaking into a persisted value.
        string shortfallSummary = string.Join("; ", shortfalls.Select(s => $"{s.Item.ProductId}: -{s.Shortfall.ToString(CultureInfo.InvariantCulture)}"));
        string text = $"Transit loss on {transferNumber}: {discrepancyReason} ({shortfallSummary})";
        if (text.Length <= 500)
        {
            return text;
        }

        // INV-FIX-7/low: a plain text[..500] can land exactly between a surrogate pair (an emoji,
        // or certain Arabic presentation forms) and produce an unpaired surrogate - invalid UTF-16
        // that later throws or mangles on re-encoding. Back off one character when the cut point
        // would split a pair.
        int cut = 500;
        if (char.IsHighSurrogate(text[cut - 1]) && char.IsLowSurrogate(text[cut]))
        {
            cut--;
        }

        return text[..cut];
    }
}
