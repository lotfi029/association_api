using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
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
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.WarehouseType).Must(s => EnumInput.TryParseDefined<WarehouseType>(s, out _))
            .WithMessage("اختر نوع المخزن.");
        RuleFor(c => c.CategoryId).NotEmpty().WithMessage("اختر فئة المخزن.");
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Inventory.Warehouses.Update. Org-wide administration - not warehouse-scoped, same
/// reasoning as <see cref="CreateWarehouseHandler"/>.</summary>
internal sealed class UpdateWarehouseHandler(InventoryDbContext db, IFundDirectory funds) : ICommandHandler<UpdateWarehouseCommand>
{
    public async Task<Result> HandleAsync(UpdateWarehouseCommand command, CancellationToken ct = default)
    {
        Warehouse? warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == command.Id, ct);
        if (warehouse is null)
        {
            return Result.Failure(WarehouseErrors.NotFound);
        }

        // INV-FIX-7/R4: parsed the same way the validator checked it (case-insensitive,
        // EnumInput.TryParseDefined), not a case-sensitive Enum.Parse.
        if (!EnumInput.TryParseDefined(command.WarehouseType, out WarehouseType warehouseType))
        {
            return Result.Failure(Error.Unexpected($"'{command.WarehouseType}' is not a valid WarehouseType despite validation."));
        }

        Result category = await WarehouseFunds.CheckCategoryAsync(db, command.CategoryId, warehouse.CategoryId, ct);
        if (category.IsFailure)
        {
            return category;
        }

        Result updateResult = warehouse.Update(command.NameAr, warehouseType, command.Address, command.Notes);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        Result<Guid?> fund = await WarehouseFunds.ResolveAsync(funds, command.FundId, warehouse.FundId, ct);
        if (fund.IsFailure)
        {
            return fund.Error;
        }

        warehouse.SetCategory(command.CategoryId);
        warehouse.SetFund(fund.Value);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
