using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Application.Features.Ordering;
using Inventory.Contracts.Units;
using Inventory.Domain.Errors;
using Inventory.Domain.Lookups;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Units;

internal sealed class CreateUnitOfMeasureValidator : AbstractValidator<CreateUnitOfMeasureCommand>
{
    public CreateUnitOfMeasureValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.Symbol).MaximumLength(10);
        RuleFor(c => c.SortOrder).InclusiveBetween(1, 100_000).When(c => c.SortOrder is not null);
    }
}

internal sealed class CreateUnitOfMeasureHandler(InventoryDbContext db) : ICommandHandler<CreateUnitOfMeasureCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateUnitOfMeasureCommand command, CancellationToken ct = default)
    {
        await LookupOrder.LockAsync(db, LookupOrder.UnitsKey, ct);
        if (await UnitNames.TakenAsync(db, command.NameAr, null, ct))
        {
            return UnitOfMeasureErrors.NameTaken;
        }

        int sortOrder;
        if (command.SortOrder is { } requested)
        {
            if (await db.UnitsOfMeasure.Where(u => u.SortOrder == requested).Select(u => u.NameAr).FirstOrDefaultAsync(ct) is { } holder)
            {
                return LookupErrors.SortOrderTaken(requested, holder);
            }

            sortOrder = requested;
        }
        else
        {
            sortOrder = await LookupOrder.NextAsync(db.UnitsOfMeasure.Select(u => u.SortOrder), ct);
        }

        Result<UnitOfMeasure> unitResult = UnitOfMeasure.Create(await LookupCodes.UnitAsync(db, ct), command.NameAr, command.Symbol, command.AllowsFractions).AddTo(db.UnitsOfMeasure);
        if (unitResult.IsFailure)
        {
            return unitResult.Error;
        }

        UnitOfMeasure unit = unitResult.Value!;
        unit.SetSortOrder(sortOrder);
        await db.SaveChangesAsync(ct);
        return Result.Success(unit.Id);
    }
}
