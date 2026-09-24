using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Warehouses;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

internal sealed class UpdateWarehouseValidator : AbstractValidator<UpdateWarehouseCommand>
{
    public UpdateWarehouseValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Code).NotEmpty().MaximumLength(50);
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NameEn).MaximumLength(150);
        RuleFor(c => c.WarehouseType).Must(s => EnumInput.TryParseDefined<WarehouseType>(s, out _))
            .WithMessage("WarehouseType must be a valid warehouse type.");
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Inventory.Warehouses.Update. Org-wide administration - not warehouse-scoped, same
/// reasoning as <see cref="CreateWarehouseHandler"/>.</summary>
internal sealed class UpdateWarehouseHandler(InventoryDbContext db) : ICommandHandler<UpdateWarehouseCommand>
{
    public async Task<Result> HandleAsync(UpdateWarehouseCommand command, CancellationToken ct = default)
    {
        Warehouse? warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == command.Id, ct);
        if (warehouse is null)
        {
            return Result.Failure(WarehouseErrors.NotFound);
        }

        if (await db.Warehouses.AnyAsync(w => w.Code == command.Code && w.Id != command.Id, ct))
        {
            return Result.Failure(WarehouseErrors.CodeTaken);
        }

        WarehouseType warehouseType = Enum.Parse<WarehouseType>(command.WarehouseType);
        warehouse.Update(command.Code, command.NameAr, command.NameEn, warehouseType, command.Address, command.Notes);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
