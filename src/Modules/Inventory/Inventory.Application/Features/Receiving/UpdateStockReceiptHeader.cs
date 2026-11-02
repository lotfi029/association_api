using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Receiving;
using Inventory.Domain.Errors;
using Inventory.Domain.Receiving;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Seasons;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Receiving;

internal sealed class UpdateStockReceiptHeaderValidator : AbstractValidator<UpdateStockReceiptHeaderCommand>
{
    public UpdateStockReceiptHeaderValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.SupplierId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.ContributionKindId).NotEmpty();
        RuleFor(c => c.ReferenceNumber).MaximumLength(100);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

internal sealed class UpdateStockReceiptHeaderHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, ISupplierDirectory supplierDirectory, IKitchenSeasonReader seasons)
    : ICommandHandler<UpdateStockReceiptHeaderCommand>
{
    public async Task<Result> HandleAsync(UpdateStockReceiptHeaderCommand command, CancellationToken ct = default)
    {
        StockReceipt? receipt = await db.StockReceipts.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (receipt is null)
        {
            return Result.Failure(ReceivingErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, receipt.WarehouseId, InventoryPermissions.Receipts.Update, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (receipt.Status != Domain.Enums.ReceiptStatus.Draft)
        {
            return Result.Failure(ReceivingErrors.NotDraft);
        }

        // FIX-1 (A7): a receipt against a purchase order keeps the PO's warehouse and supplier.
        if (receipt.PurchaseOrderId is not null && (command.WarehouseId != receipt.WarehouseId || command.SupplierId != receipt.SupplierId))
        {
            return Result.Failure(ReceivingErrors.PurchaseOrderMismatch);
        }

        // Moving a Draft to a different warehouse is itself a scope-sensitive change - the
        // NEW warehouse must also be in the caller's own scope, not just the old one.
        if (command.WarehouseId != receipt.WarehouseId)
        {
            Result newScope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, command.WarehouseId, InventoryPermissions.Receipts.Update, ct);
            if (newScope.IsFailure)
            {
                return Result.Failure(newScope.Error);
            }
        }

        // split-sup-ben Phase 3: Supplier now lives in its own module/schema - existence is
        // checked through ISupplierDirectory rather than a direct db.Suppliers query.
        if ((await supplierDirectory.GetAsync([command.SupplierId], ct)).Count == 0)
        {
            return Result.Failure(ReceivingErrors.SupplierNotFound);
        }

        Domain.Lookups.ContributionKind? kind = await db.ContributionKinds.FirstOrDefaultAsync(k => k.Id == command.ContributionKindId, ct);
        if (kind is null)
        {
            return Result.Failure(ReceivingErrors.ContributionKindNotFound);
        }

        // INV-FIX-5/M8: same checks as CreateStockReceiptHandler - a header edit can move a Draft
        // onto an inactive or non-routing kind just as easily as creating it there in the first
        // place.
        if (!kind.IsActive)
        {
            return Result.Failure(ReceivingErrors.ContributionKindInactive);
        }

        if (!kind.RoutesToInventory)
        {
            return Result.Failure(ReceivingErrors.KindDoesNotRouteToInventory);
        }

        // SE-A1 (N4): moving a Draft between warehouses re-derives its season (a kitchen store needs an
        // Active one).
        if (command.WarehouseId != receipt.WarehouseId)
        {
            Result<Guid?> season = await KitchenStoreSeason.ResolveAsync(db, seasons, command.WarehouseId, null, required: true, ct);
            if (season.IsFailure)
            {
                return Result.Failure(season.Error);
            }

            receipt.StampSeason(season.Value);
        }

        Result updateHeaderResult = receipt.UpdateHeader(command.SupplierId, command.WarehouseId, command.ContributionKindId, command.ReceiptDate, command.ReferenceNumber, command.Notes);
        if (updateHeaderResult.IsFailure)
        {
            return updateHeaderResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
