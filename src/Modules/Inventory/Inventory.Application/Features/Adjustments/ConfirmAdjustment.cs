using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Adjustments;
using Inventory.Domain;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Adjustments;

internal sealed class ConfirmAdjustmentValidator : AbstractValidator<ConfirmAdjustmentCommand>
{
    public ConfirmAdjustmentValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Adjustments.Confirm. FR-ADJ-003: where the adjustment's own total absolute
/// difference exceeds the real <c>Inventory.AdjustmentApprovalThreshold</c> setting, the creating
/// user cannot confirm it themselves. N9 update: reads the live setting via
/// <see cref="InventorySettingsReader"/> - N8's own session hardcoded this to its FR-stated
/// default (0, "off") since no <c>inv.Settings</c> table existed yet.</summary>
internal sealed class ConfirmAdjustmentHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ConfirmAdjustmentCommand>
{
    public async Task<Result> HandleAsync(ConfirmAdjustmentCommand command, CancellationToken ct = default)
    {
        StockAdjustment? adjustment = await db.StockAdjustments.FirstOrDefaultAsync(a => a.Id == command.Id, ct);
        if (adjustment is null)
        {
            return Result.Failure(AdjustmentErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, adjustment.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (adjustment.Status != AdjustmentStatus.Draft)
        {
            return Result.Failure(AdjustmentErrors.NotDraft);
        }

        List<StockAdjustmentItem> items = await db.StockAdjustmentItems.Where(i => i.AdjustmentId == adjustment.Id).ToListAsync(ct);
        if (items.Count == 0)
        {
            return Result.Failure(AdjustmentErrors.NoItems);
        }

        // INV-FIX-1/B5: a defensive re-check, not the primary guard (AddAdjustmentItemHandler's
        // own check is that) - two concurrent AddAdjustmentItem calls for the same (product,
        // batch) could otherwise both pass that check before either commits.
        IGrouping<(Guid ProductId, Guid BatchId), StockAdjustmentItem>? duplicateGroup = items
            .GroupBy(i => (i.ProductId, i.BatchId))
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicateGroup is not null)
        {
            return Result.Failure(AdjustmentErrors.DuplicateLine(duplicateGroup.Key.ProductId, duplicateGroup.Key.BatchId));
        }

        var confirmingEmployeeId = Guid.Parse(currentUser.UserId!);
        decimal threshold = await InventorySettingsReader.GetDecimalAsync(db, SettingKeys.AdjustmentApprovalThreshold, 0m, ct);
        decimal totalAbsoluteDifference = items.Sum(i => Math.Abs(i.CountedQuantity - i.SystemQuantity));
        bool needsSecondConfirmer = totalAbsoluteDifference > threshold;
        if (needsSecondConfirmer && adjustment.CreatedByEmployeeId == confirmingEmployeeId)
        {
            return Result.Failure(AdjustmentErrors.CannotConfirmOwnAdjustment);
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        // INV-FIX-1/B5: TryApplyCountAsync is a single atomic compare-and-set - it applies
        // CountedQuantity ONLY if the row's current quantity still equals the line's own
        // SystemQuantity snapshot. Previously this loop moved stock by a raw
        // (Counted - System) delta with no check that stock still equalled System, so a stale
        // snapshot (another confirmed document moved the same batch after this line was added)
        // applied its stale delta on top of the NEW quantity rather than being rejected. Checked
        // for every line, including a zero-difference one - a snapshot that no longer matches
        // reality is stale regardless of what the count itself says.
        foreach (StockAdjustmentItem item in items)
        {
            bool applied = await StockEngine.TryApplyCountAsync(
                db, item.ProductId, adjustment.WarehouseId, item.BatchId, item.SystemQuantity, item.CountedQuantity, ct);
            if (!applied)
            {
                return Result.Failure(AdjustmentErrors.StockChangedSinceCount(item.ProductId));
            }

            decimal difference = item.CountedQuantity - item.SystemQuantity;
            if (difference == 0)
            {
                continue;
            }

            StockTransactionWriter.Record(
                db, item.ProductId, adjustment.WarehouseId, item.BatchId, difference, StockTransactionType.Adjustment,
                now, nameof(StockAdjustment), adjustment.Id, confirmingEmployeeId);
        }

        adjustment.Confirm(confirmingEmployeeId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
