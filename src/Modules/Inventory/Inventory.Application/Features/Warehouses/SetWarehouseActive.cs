using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Warehouses;
using Inventory.Domain.Errors;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

internal sealed class SetWarehouseActiveValidator : AbstractValidator<SetWarehouseActiveCommand>
{
    public SetWarehouseActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Warehouses.ChangeStatus. Org-wide administration - not warehouse-scoped,
/// same reasoning as <see cref="CreateWarehouseHandler"/>.</summary>
internal sealed class SetWarehouseActiveHandler(InventoryDbContext db, IKitchenWarehouseReader kitchenWarehouses, IWarehouseDirectory warehouses) : ICommandHandler<SetWarehouseActiveCommand>
{
    public async Task<Result> HandleAsync(SetWarehouseActiveCommand command, CancellationToken ct = default)
    {
        Warehouse? warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == command.Id, ct);
        if (warehouse is null)
        {
            return Result.Failure(WarehouseErrors.NotFound);
        }

        if (command.IsActive)
        {
            warehouse.Activate();
        }
        else
        {
            // KLF (M6): the default kitchen warehouse stays active - choose another default in «مخازن المطبخ» first.
            if (warehouse.IsActive && await kitchenWarehouses.IsDefaultAsync(warehouse.Id, ct))
            {
                return Result.Failure(WarehouseErrors.KitchenDefault);
            }

            if (warehouse.IsActive && (await warehouses.GetNeedsDefaultAsync(ct))?.Id == warehouse.Id)
            {
                return Result.Failure(WarehouseErrors.NeedsDefault);
            }

            // RVF: a warehouse with stock, open documents, units or lendings can't be switched off - they would be stranded.
            if (warehouse.IsActive && await WarehouseKitchenLink.HasOpenItemsAsync(db, warehouse.Id, ct))
            {
                return Result.Failure(WarehouseErrors.HasOpenItems);
            }

            warehouse.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
