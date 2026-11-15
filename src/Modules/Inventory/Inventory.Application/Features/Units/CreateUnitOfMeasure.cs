using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts.Units;
using Inventory.Domain.Lookups;
using Inventory.Infrastructure;
using SharedKernel;

namespace Inventory.Application.Features.Units;

internal sealed class CreateUnitOfMeasureValidator : AbstractValidator<CreateUnitOfMeasureCommand>
{
    public CreateUnitOfMeasureValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.Symbol).MaximumLength(10);
    }
}

internal sealed class CreateUnitOfMeasureHandler(InventoryDbContext db) : ICommandHandler<CreateUnitOfMeasureCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateUnitOfMeasureCommand command, CancellationToken ct = default)
    {
        Result<UnitOfMeasure> unitResult = UnitOfMeasure.Create(await LookupCodes.UnitAsync(db, ct), command.NameAr, command.Symbol, command.AllowsFractions).AddTo(db.UnitsOfMeasure);
        if (unitResult.IsFailure)
        {
            return unitResult.Error;
        }

        UnitOfMeasure unit = unitResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(unit.Id);
    }
}
