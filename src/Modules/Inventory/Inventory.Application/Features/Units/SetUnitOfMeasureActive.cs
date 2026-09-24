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
