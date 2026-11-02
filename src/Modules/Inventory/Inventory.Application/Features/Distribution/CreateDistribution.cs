using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Distribution;

internal sealed class CreateDistributionValidator : AbstractValidator<CreateDistributionCommand>
{
    public CreateDistributionValidator(ISupplierDirectory suppliers)
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Notes).MaximumLength(500);

        // DS-A (A7): the source and its supplier, 400 field errors.
        RuleFor(c => c.Source).Must(DistributionSourceRules.IsValid).WithMessage("مصدر الصرف غير صالح.");
        RuleFor(c => c.SupplierId).NotNull().When(c => DistributionSourceRules.IsSupplier(c.Source))
            .WithMessage("يجب اختيار المورد أو المتبرع عند الصرف من مورد.");
        RuleFor(c => c.SupplierId).Null().When(c => DistributionSourceRules.IsValid(c.Source) && !DistributionSourceRules.IsSupplier(c.Source))
            .WithMessage("لا يُحدَّد مورد إلا عند اختيار مصدر «مورد / متبرع».");
        RuleFor(c => c.SupplierId)
            .MustAsync((id, ct) => DistributionSourceRules.IsActiveSupplierAsync(suppliers, id!.Value, ct))
            .When(c => DistributionSourceRules.IsSupplier(c.Source) && c.SupplierId is not null)
            .WithMessage("المورد أو المتبرع غير موجود أو غير نشط.");
    }
}

/// <summary>Inventory.Distributions.Create. FR-DST-001: header only, Draft - lines are added
/// separately. <c>IssuedByEmployeeId</c> is the caller, never a request field. DS-A: the header
/// carries its stock source (<c>Any</c> by default).</summary>
internal sealed class CreateDistributionHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, IFamilyDirectory beneficiaryDirectory)
    : ICommandHandler<CreateDistributionCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateDistributionCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        // KS-A1 (S4): beneficiary distributions never use a kitchen store.
        if (await db.Warehouses.AnyAsync(w => w.Id == command.WarehouseId && w.KitchenId != null, ct))
        {
            return Result.Failure<Guid>(DistributionErrors.WarehouseIsKitchenStore);
        }

        // BS-A4: the link guard (shared lock, then the directory read) - a new distribution needs an existing, active
        // beneficiary, and a concurrent delete can't slip between this check and the insert.
        switch (await FamilyLinkGuard.CheckAsync(db, beneficiaryDirectory, command.FamilyId, ct))
        {
            case FamilyLinkState.NotFound:
                return Result.Failure<Guid>(DistributionErrors.BeneficiaryNotFound);
            case FamilyLinkState.Inactive:
                return Result.Failure<Guid>(DistributionErrors.BeneficiaryInactive);
        }

        string number = await DocumentNumbering.NextAsync(db, "dst_number_seq", "DST", 6, ct);
        var issuedByEmployeeId = Guid.Parse(currentUser.UserId!);
        DistributionSource source = DistributionSourceRules.Parse(command.Source);

        Result<Domain.Distribution.Distribution> distributionResult = Domain.Distribution.Distribution.Create(
            number, command.FamilyId, command.WarehouseId, command.DistributionDate, issuedByEmployeeId, command.Notes,
            source, source == DistributionSource.Supplier ? command.SupplierId : null).AddTo(db.Distributions);
        if (distributionResult.IsFailure)
        {
            return distributionResult.Error;
        }

        Domain.Distribution.Distribution distribution = distributionResult.Value!;

        await db.SaveChangesAsync(ct);
        return Result.Success(distribution.Id);
    }
}
