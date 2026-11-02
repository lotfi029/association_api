using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Domain.Enums;
using Suppliers.Domain.Errors;
using Suppliers.Infrastructure;

namespace Suppliers.Application.Features;

internal sealed class UpdateSupplierValidator : AbstractValidator<UpdateSupplierCommand>
{
    public UpdateSupplierValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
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

internal sealed class UpdateSupplierHandler(SuppliersDbContext db) : ICommandHandler<UpdateSupplierCommand>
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

        Result updateResult = supplier.Update(
            command.NameAr, supplierType, command.Phone, command.Email,
            command.Address, command.ContactPerson, command.TaxNumber, command.Notes);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }


        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
