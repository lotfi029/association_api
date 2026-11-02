using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Transfers;
using Inventory.Domain.Errors;
using Inventory.Domain.Transfers;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Transfers;

internal sealed class CreateTransferValidator : AbstractValidator<CreateTransferCommand>
{
    public CreateTransferValidator()
    {
        RuleFor(c => c.SourceWarehouseId).NotEmpty();
        RuleFor(c => c.DestinationWarehouseId).NotEmpty();
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Inventory.Transfers.Create. FR-TRF-002/003: the actor must be in the SOURCE
/// warehouse's scope to create a transfer out of it - the destination's own scope is checked
/// separately, at Receive.</summary>
internal sealed class CreateTransferHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : ICommandHandler<CreateTransferCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateTransferCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.SourceWarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        // RV3 (INV-F14): its own 400, not a misleading 404 (the warehouse exists and is in scope).
        if (command.SourceWarehouseId == command.DestinationWarehouseId)
        {
            return Result.Failure<Guid>(TransferErrors.SameWarehouse);
        }

        if (!await db.Warehouses.AnyAsync(w => w.Id == command.DestinationWarehouseId, ct))
        {
            return Result.Failure<Guid>(WarehouseErrors.NotFound);
        }

        string number = await DocumentNumbering.NextAsync(db, "trf_number_seq", "TRF", 6, ct);
        Result<StockTransfer> transferResult = StockTransfer.Create(number, command.SourceWarehouseId, command.DestinationWarehouseId, command.Notes);
        if (transferResult.IsFailure)
        {
            return transferResult.Error;
        }

        StockTransfer transfer = transferResult.Value!;

        db.StockTransfers.Add(transfer);
        await db.SaveChangesAsync(ct);
        return Result.Success(transfer.Id);
    }
}
