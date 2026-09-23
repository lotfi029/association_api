using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Receiving;
using Inventory.Domain.Errors;
using Inventory.Domain.Receiving;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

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

internal sealed class UpdateStockReceiptHeaderHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : ICommandHandler<UpdateStockReceiptHeaderCommand>
{
    public async Task<Result> HandleAsync(UpdateStockReceiptHeaderCommand command, CancellationToken ct = default)
    {
        StockReceipt? receipt = await db.StockReceipts.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (receipt is null)
        {
            return Result.Failure(ReceivingErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, receipt.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (receipt.Status != Domain.Enums.ReceiptStatus.Draft)
        {
            return Result.Failure(ReceivingErrors.NotDraft);
        }

        // Moving a Draft to a different warehouse is itself a scope-sensitive change - the
        // NEW warehouse must also be in the caller's own scope, not just the old one.
        if (command.WarehouseId != receipt.WarehouseId)
        {
            Result newScope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
            if (newScope.IsFailure)
            {
                return Result.Failure(newScope.Error);
            }
        }

        if (!await db.Suppliers.AnyAsync(s => s.Id == command.SupplierId, ct))
        {
            return Result.Failure(ReceivingErrors.SupplierNotFound);
        }

        if (!await db.ContributionKinds.AnyAsync(k => k.Id == command.ContributionKindId, ct))
        {
            return Result.Failure(ReceivingErrors.ContributionKindNotFound);
        }

        receipt.UpdateHeader(command.SupplierId, command.WarehouseId, command.ContributionKindId, command.ReceiptDate, command.ReferenceNumber, command.Notes);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
