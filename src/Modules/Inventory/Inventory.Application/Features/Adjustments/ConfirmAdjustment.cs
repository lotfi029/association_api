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

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, adjustment.WarehouseId, ct);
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

        var confirmingEmployeeId = Guid.Parse(currentUser.UserId!);
        decimal threshold = await InventorySettingsReader.GetDecimalAsync(db, SettingKeys.AdjustmentApprovalThreshold, 0m, ct);
        decimal totalAbsoluteDifference = items.Sum(i => Math.Abs(i.CountedQuantity - i.SystemQuantity));
        bool needsSecondConfirmer = totalAbsoluteDifference > threshold;
        if (needsSecondConfirmer && adjustment.CreatedByEmployeeId == confirmingEmployeeId)
        {
            return Result.Failure(AdjustmentErrors.CannotConfirmOwnAdjustment);
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (StockAdjustmentItem item in items)
        {
            decimal difference = item.CountedQuantity - item.SystemQuantity;
            if (difference == 0)
            {
                continue;
            }

            if (difference > 0)
            {
                await StockEngine.IncrementAsync(db, item.ProductId, adjustment.WarehouseId, item.BatchId, difference, ct);
            }
            else
            {
                bool decremented = await StockEngine.TryDecrementAsync(db, item.ProductId, adjustment.WarehouseId, item.BatchId, -difference, ct);
                if (!decremented)
                {
                    return Result.Failure(AdjustmentErrors.StockChangedConcurrently);
                }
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
