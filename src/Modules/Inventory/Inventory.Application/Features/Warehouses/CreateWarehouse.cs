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

internal sealed class CreateWarehouseValidator : AbstractValidator<CreateWarehouseCommand>
{
    public CreateWarehouseValidator()
    {
        RuleFor(c => c.Code).NotEmpty().MaximumLength(50);
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NameEn).MaximumLength(150);
        RuleFor(c => c.WarehouseType).Must(s => EnumInput.TryParseDefined<WarehouseType>(s, out _))
            .WithMessage("WarehouseType must be a valid warehouse type.");
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Inventory.Warehouses.Create. Org-wide administration - not warehouse-scoped, matching
/// Hr's own CreateEmployeeHandler precedent (an org-wide create is never restricted by the
/// caller's own scope).</summary>
internal sealed class CreateWarehouseHandler(InventoryDbContext db) : ICommandHandler<CreateWarehouseCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateWarehouseCommand command, CancellationToken ct = default)
    {
        if (await db.Warehouses.AnyAsync(w => w.Code == command.Code, ct))
        {
            return Result.Failure<Guid>(WarehouseErrors.CodeTaken);
        }

        WarehouseType warehouseType = Enum.Parse<WarehouseType>(command.WarehouseType);
        var warehouse = Warehouse.Create(command.Code, command.NameAr, command.NameEn, warehouseType, command.Address, command.Notes);

        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync(ct);
        return Result.Success(warehouse.Id);
    }
}
