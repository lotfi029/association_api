using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Units;
using Inventory.Domain.Errors;
using Inventory.Domain.Lookups;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Units;

internal sealed class UpdateUnitOfMeasureValidator : AbstractValidator<UpdateUnitOfMeasureCommand>
{
    public UpdateUnitOfMeasureValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.Symbol).MaximumLength(10);
    }
}

internal sealed class UpdateUnitOfMeasureHandler(InventoryDbContext db) : ICommandHandler<UpdateUnitOfMeasureCommand>
{
    public async Task<Result> HandleAsync(UpdateUnitOfMeasureCommand command, CancellationToken ct = default)
    {
        UnitOfMeasure? unit = await db.UnitsOfMeasure.FirstOrDefaultAsync(u => u.Id == command.Id, ct);
        if (unit is null)
        {
            return Result.Failure(UnitOfMeasureErrors.NotFound);
        }

        // RV3 (INV-F2): turning fractions OFF while stock of this unit already exists would strand any
        // fractional quantity on hand (FR-UOM-002 then refuses to move it). A product has a batch once any
        // stock moved for it. INV3: an item whose stock unit this is and that has a ledger row is the test.
        if (unit.AllowsFractions && !command.AllowsFractions
            && await Inventory.Infrastructure.Items.ItemUsage.UomHasMovementsAsync(db, unit.Id, ct))
        {
            return Result.Failure(UnitOfMeasureErrors.FractionsLocked);
        }

        // INV3 (D15): a lending item's stock unit takes whole numbers only.
        if (!unit.AllowsFractions && command.AllowsFractions && await db.Items.AnyAsync(i => i.StockUomId == unit.Id && i.IsLendable, ct))
        {
            return Result.Failure(Domain.Errors.ItemErrors.LendableNeedsWholeUnit);
        }

        Result updateResult = unit.Update(command.NameAr, command.Symbol, command.AllowsFractions);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
