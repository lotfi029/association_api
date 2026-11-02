using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Adjustments;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Adjustments;

internal sealed class CancelAdjustmentValidator : AbstractValidator<CancelAdjustmentCommand>
{
    public CancelAdjustmentValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>
/// RV3 (INV-F6): discards a Draft adjustment - status Cancelled, never a delete (BR-007), no stock
/// effect (nothing was counted into stock yet). An abandoned Draft used to block re-linking its
/// warehouse to a kitchen forever (<c>WarehouseKitchenLink.IsLockedAsync</c> counts Drafts), with
/// confirming a bogus count as the only way out. Gated like editing the Draft (Adjustments.Create, or
/// Kitchen.Store.Operate on a kitchen store) - adjustments have no Cancel permission (the N8
/// asymmetry). Order: route permission (403) → warehouse scope (404) → state (409).
/// </summary>
internal sealed class CancelAdjustmentHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : ICommandHandler<CancelAdjustmentCommand>
{
    public async Task<Result> HandleAsync(CancelAdjustmentCommand command, CancellationToken ct = default)
    {
        StockAdjustment? adjustment = await db.StockAdjustments.FirstOrDefaultAsync(a => a.Id == command.Id, ct);
        if (adjustment is null)
        {
            return Result.Failure(AdjustmentErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(
            db, warehouseContext, currentUser, adjustment.WarehouseId, InventoryPermissions.Adjustments.Create, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (adjustment.Status != AdjustmentStatus.Draft)
        {
            return Result.Failure(AdjustmentErrors.NotDraft);
        }

        Result cancelDraftResult = adjustment.CancelDraft();
        if (cancelDraftResult.IsFailure)
        {
            return cancelDraftResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
