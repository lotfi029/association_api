using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Suppliers;
using Inventory.Domain.Enums;
using Inventory.Domain.Suppliers;
using Inventory.Infrastructure;
using SharedKernel;

namespace Inventory.Application.Features.Suppliers;

internal sealed class CreateSupplierValidator : AbstractValidator<CreateSupplierCommand>
{
    public CreateSupplierValidator()
    {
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

/// <summary>Inventory.Suppliers.Create. ADR-INV-007: Vendor is a <see cref="SupplierType"/>
/// value, not a separate entity - a donor and a supplier are the same table.</summary>
internal sealed class CreateSupplierHandler(InventoryDbContext db) : ICommandHandler<CreateSupplierCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateSupplierCommand command, CancellationToken ct = default)
    {
        SupplierType supplierType = Enum.Parse<SupplierType>(command.SupplierType);
        var supplier = Supplier.Create(
            command.NameAr, command.NameEn, supplierType, command.Phone, command.Email,
            command.Address, command.ContactPerson, command.TaxNumber, command.Notes);

        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync(ct);
        return Result.Success(supplier.Id);
    }
}
