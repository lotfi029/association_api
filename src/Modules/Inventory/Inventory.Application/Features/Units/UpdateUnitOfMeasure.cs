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
        RuleFor(c => c.NameEn).MaximumLength(150);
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

        unit.Update(command.NameAr, command.NameEn, command.Symbol, command.AllowsFractions);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
