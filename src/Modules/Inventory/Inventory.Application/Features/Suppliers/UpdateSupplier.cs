using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Suppliers;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Suppliers;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Suppliers;

internal sealed class UpdateSupplierValidator : AbstractValidator<UpdateSupplierCommand>
{
    public UpdateSupplierValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NameEn).MaximumLength(150);
        RuleFor(c => c.SupplierType).Must(s => EnumInput.TryParseDefined<SupplierType>(s, out _))
            .WithMessage("SupplierType must be a valid supplier type.");
        RuleFor(c => c.Phone).MaximumLength(30);
        RuleFor(c => c.Email).MaximumLength(200);
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.ContactPerson).MaximumLength(150);
        RuleFor(c => c.TaxNumber).MaximumLength(50);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

internal sealed class UpdateSupplierHandler(InventoryDbContext db) : ICommandHandler<UpdateSupplierCommand>
{
    public async Task<Result> HandleAsync(UpdateSupplierCommand command, CancellationToken ct = default)
    {
        Supplier? supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (supplier is null)
        {
            return Result.Failure(SupplierErrors.NotFound);
        }

        // INV-FIX-7/R4: parsed the same way the validator checked it (case-insensitive,
        // EnumInput.TryParseDefined), not a case-sensitive Enum.Parse - see CreateSupplierHandler's
        // own doc comment for the regression this closes.
        if (!EnumInput.TryParseDefined(command.SupplierType, out SupplierType supplierType))
        {
            return Result.Failure(Error.Unexpected($"'{command.SupplierType}' is not a valid SupplierType despite validation."));
        }

        supplier.Update(
            command.NameAr, command.NameEn, supplierType, command.Phone, command.Email,
            command.Address, command.ContactPerson, command.TaxNumber, command.Notes);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
