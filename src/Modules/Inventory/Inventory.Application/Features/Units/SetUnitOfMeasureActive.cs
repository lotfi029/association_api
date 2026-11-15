using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Units;
using Inventory.Domain.Errors;
using Inventory.Domain.Lookups;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Units;

internal sealed class SetUnitOfMeasureActiveValidator : AbstractValidator<SetUnitOfMeasureActiveCommand>
{
    public SetUnitOfMeasureActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

internal sealed class SetUnitOfMeasureActiveHandler(InventoryDbContext db) : ICommandHandler<SetUnitOfMeasureActiveCommand>
{
    public async Task<Result> HandleAsync(SetUnitOfMeasureActiveCommand command, CancellationToken ct = default)
    {
        UnitOfMeasure? unit = await db.UnitsOfMeasure.FirstOrDefaultAsync(u => u.Id == command.Id, ct);
        if (unit is null)
        {
            return Result.Failure(UnitOfMeasureErrors.NotFound);
        }

        // INV3 (WORKFLOWS §2.1): an item's stock unit can't be deactivated.
        if (!command.IsActive && await db.Items.AnyAsync(i => i.StockUomId == unit.Id && i.IsActive, ct))
        {
            return Result.Failure(Domain.Errors.ItemErrors.UomInUse);
        }

        if (command.IsActive)
        {
            unit.Activate();
        }
        else
        {
            unit.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
