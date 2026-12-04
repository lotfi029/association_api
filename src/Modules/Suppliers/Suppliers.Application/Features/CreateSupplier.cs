using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using SharedKernel;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Domain.Types;
using Suppliers.Infrastructure;

namespace Suppliers.Application.Features;

internal sealed class CreateSupplierValidator : AbstractValidator<CreateSupplierCommand>
{
    public CreateSupplierValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c).Must(c => c.SupplierTypeId is { } id && id != Guid.Empty || !string.IsNullOrWhiteSpace(c.SupplierType))
            .WithName("SupplierType").WithMessage("اختر نوع المورد.");
        RuleFor(c => c.SupplierType).MaximumLength(40);
        RuleFor(c => c.Phone).MaximumLength(30);
        RuleFor(c => c.Email).MaximumLength(200);
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.ContactPerson).MaximumLength(150);
        RuleFor(c => c.TaxNumber).MaximumLength(50);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Inventory.Suppliers.Create. ADR-INV-007: a donor and a supplier are the same table; PNK D13: the type is a
/// user-managed row.</summary>
internal sealed class CreateSupplierHandler(SuppliersDbContext db) : ICommandHandler<CreateSupplierCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateSupplierCommand command, CancellationToken ct = default)
    {
        Result<SupplierType> type = await SupplierTypeInput.ResolveAsync(db, command.SupplierTypeId, command.SupplierType, null, ct);
        if (type.IsFailure)
        {
            return type.Error;
        }

        Result<Supplier> supplierResult = Supplier.Create(
            command.NameAr, type.Value!.Id, command.Phone, command.Email,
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
