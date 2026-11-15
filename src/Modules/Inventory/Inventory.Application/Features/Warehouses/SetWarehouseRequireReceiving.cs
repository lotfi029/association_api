using BuildingBlocks.Messaging;
using Inventory.Contracts.Warehouses;
using Inventory.Domain.Errors;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

/// <summary>D2: <c>PUT warehouses/{id}/require-receiving</c> (<c>Inventory.Warehouses.Update</c>, org-wide master data like the
/// rest of warehouse administration). INV3: a transfer into a warehouse with the flag is two-step (D3).</summary>
internal sealed class SetWarehouseRequireReceivingHandler(InventoryDbContext db) : ICommandHandler<SetWarehouseRequireReceivingCommand>
{
    public async Task<Result> HandleAsync(SetWarehouseRequireReceivingCommand command, CancellationToken ct = default)
    {
        Warehouse? warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == command.WarehouseId, ct);
        if (warehouse is null)
        {
            return Result.Failure(WarehouseErrors.NotFound);
        }

        // KV2 (KC-5, SU-2): a kitchen store always requires receiving - the kitchen confirms what arrives.
        if (warehouse.KitchenId is not null && !command.RequireReceiving)
        {
            return Result.Failure(WarehouseErrors.KitchenStoreRequiresReceiving);
        }

        warehouse.SetRequireReceiving(command.RequireReceiving);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
