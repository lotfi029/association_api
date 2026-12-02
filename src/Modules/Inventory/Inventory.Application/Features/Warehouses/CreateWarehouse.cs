using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
using FluentValidation;
using Inventory.Contracts.Warehouses;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

internal sealed class CreateWarehouseValidator : AbstractValidator<CreateWarehouseCommand>
{
    public CreateWarehouseValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.WarehouseType).Must(s => EnumInput.TryParseDefined<WarehouseType>(s, out _))
            .WithMessage("اختر نوع المخزن.");
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Inventory.Warehouses.Create. Org-wide administration - not warehouse-scoped, matching
/// Hr's own CreateEmployeeHandler precedent (an org-wide create is never restricted by the
/// caller's own scope).</summary>
internal sealed class CreateWarehouseHandler(InventoryDbContext db, IKitchenDirectory kitchens, IFundDirectory funds) : ICommandHandler<CreateWarehouseCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateWarehouseCommand command, CancellationToken ct = default)
    {
        // INV-FIX-7/R4: parsed the same way the validator checked it (case-insensitive,
        // EnumInput.TryParseDefined), not a case-sensitive Enum.Parse.
        if (!EnumInput.TryParseDefined(command.WarehouseType, out WarehouseType warehouseType))
        {
            return Result.Failure<Guid>(Error.Unexpected($"'{command.WarehouseType}' is not a valid WarehouseType despite validation."));
        }

        // KS-A1 (S1): a kitchen store links to an existing, active kitchen.
        if (command.KitchenId is { } kitchenId && !await WarehouseKitchenLink.KitchenIsActiveAsync(kitchens, kitchenId, ct))
        {
            return Result.Failure<Guid>(WarehouseErrors.KitchenNotFound);
        }

        Result<Guid?> fund = await WarehouseFunds.ResolveAsync(funds, command.FundId, null, command.KitchenId is not null, ct);
        if (fund.IsFailure)
        {
            return fund.Error;
        }

        Result<Warehouse> warehouseResult = Warehouse.Create(await LookupCodes.WarehouseAsync(db, ct), command.NameAr, warehouseType, command.Address, command.Notes);
        if (warehouseResult.IsFailure)
        {
            return warehouseResult.Error;
        }

        // KV2 (BRD KC-5, R1): one store per kitchen, and a kitchen store always requires receiving (supply arrives as V3
        // two-step transfers the kitchen confirms - SU-2).
        if (command.KitchenId is { } storeKitchen && await db.Warehouses.AnyAsync(w => w.KitchenId == storeKitchen && w.IsActive, ct))
        {
            return Result.Failure<Guid>(WarehouseErrors.KitchenStoreExists);
        }

        Warehouse warehouse = warehouseResult.Value!;
        warehouse.LinkToKitchen(command.KitchenId);
        warehouse.SetFund(fund.Value);
        if (command.KitchenId is not null)
        {
            warehouse.SetRequireReceiving(true);
        }

        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync(ct);
        return Result.Success(warehouse.Id);
    }
}
