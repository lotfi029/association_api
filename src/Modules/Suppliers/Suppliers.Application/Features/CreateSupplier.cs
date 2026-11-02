using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using SharedKernel;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Domain.Enums;
using Suppliers.Infrastructure;

namespace Suppliers.Application.Features;

internal sealed class CreateSupplierValidator : AbstractValidator<CreateSupplierCommand>
{
    public CreateSupplierValidator()
    {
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

/// <summary>Inventory.Suppliers.Create. ADR-INV-007: Vendor is a <see cref="SupplierType"/>
/// value, not a separate entity - a donor and a supplier are the same table.</summary>
internal sealed class CreateSupplierHandler(SuppliersDbContext db) : ICommandHandler<CreateSupplierCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateSupplierCommand command, CancellationToken ct = default)
    {
        // INV-FIX-7/R4: the validator already accepts case-insensitively via EnumInput.TryParseDefined;
        // a case-sensitive Enum.Parse here rejected a value the validator had just approved
        // ("food" passed validation, then Enum.Parse("food") threw -> 500). Parsed the same way
        // the validator checked it, with a defensive failure branch that should be unreachable.
        if (!EnumInput.TryParseDefined(command.SupplierType, out SupplierType supplierType))
        {
            return Result.Failure<Guid>(Error.Unexpected($"'{command.SupplierType}' is not a valid SupplierType despite validation."));
        }

        Result<Supplier> supplierResult = Supplier.Create(
            command.NameAr, supplierType, command.Phone, command.Email,
            command.Address, command.ContactPerson, command.TaxNumber, command.Notes);
        if (supplierResult.IsFailure)
        {
            return supplierResult.Error;
        }

        Supplier supplier = supplierResult.Value!;

        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync(ct);
        return Result.Success(supplier.Id);
    }
}
