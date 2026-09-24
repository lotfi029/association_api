using BuildingBlocks.Messaging;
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
        RuleFor(c => c.NameEn).MaximumLength(150);
        RuleFor(c => c.Symbol).MaximumLength(10);
    }
}

internal sealed class CreateUnitOfMeasureHandler(InventoryDbContext db) : ICommandHandler<CreateUnitOfMeasureCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateUnitOfMeasureCommand command, CancellationToken ct = default)
    {
        var unit = UnitOfMeasure.Create(command.NameAr, command.NameEn, command.Symbol, command.AllowsFractions);
        db.UnitsOfMeasure.Add(unit);
        await db.SaveChangesAsync(ct);
        return Result.Success(unit.Id);
    }
}
