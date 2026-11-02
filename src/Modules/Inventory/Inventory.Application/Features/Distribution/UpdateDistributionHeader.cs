using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Domain.Distribution;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Distribution;

internal sealed class UpdateDistributionHeaderValidator : AbstractValidator<UpdateDistributionHeaderCommand>
{
    public UpdateDistributionHeaderValidator(ISupplierDirectory suppliers)
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Notes).MaximumLength(500);

        // DS-A (A7): the same source rules as create, 400 field errors.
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

/// <summary>Inventory.Distributions.Update. DS-A (A11): when a Draft's warehouse or source changes and
/// it already has lines, its non-overridden lines are re-allocated at once through
/// <see cref="DistributionReallocator"/> (the same code Confirm uses), so the drawer never shows batches
/// from the old source. An overridden line that conflicts with the new source →
/// <c>Distribution.OverrideBatchNotFromSource</c>; not enough from the new source →
/// <c>Distribution.InsufficientStockFromSource</c>. Either way nothing is saved - the header stays as it
/// was (one transaction; the decorator rolls back on the failure).</summary>
internal sealed class UpdateDistributionHeaderHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, IFamilyDirectory beneficiaryDirectory, TimeProvider timeProvider)
    : ICommandHandler<UpdateDistributionHeaderCommand>
{
    public async Task<Result> HandleAsync(UpdateDistributionHeaderCommand command, CancellationToken ct = default)
    {
        Domain.Distribution.Distribution? distribution = await db.Distributions.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (distribution is null)
        {
            return Result.Failure(DistributionErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (distribution.Status != DistributionStatus.Draft)
        {
            return Result.Failure(DistributionErrors.NotDraft);
        }

        if (command.WarehouseId != distribution.WarehouseId)
        {
            Result newScope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
            if (newScope.IsFailure)
            {
                return Result.Failure(newScope.Error);
            }
        }

        // KS-A1 (S4): beneficiary distributions never use a kitchen store.
        if (await db.Warehouses.AnyAsync(w => w.Id == command.WarehouseId && w.KitchenId != null, ct))
        {
            return Result.Failure(DistributionErrors.WarehouseIsKitchenStore);
        }

        // BS-A4: a CHANGED beneficiary goes through the link guard (exists, active, no concurrent delete); an unchanged
        // one is already linked (confirm still refuses it if it became inactive).
        if (command.FamilyId != distribution.FamilyId)
        {
            switch (await FamilyLinkGuard.CheckAsync(db, beneficiaryDirectory, command.FamilyId, ct))
            {
                case FamilyLinkState.NotFound:
                    return Result.Failure(DistributionErrors.BeneficiaryNotFound);
                case FamilyLinkState.Inactive:
                    return Result.Failure(DistributionErrors.BeneficiaryInactive);
            }
        }

        DistributionSource source = DistributionSourceRules.Parse(command.Source);
        Guid? supplierId = source == DistributionSource.Supplier ? command.SupplierId : null;
        bool reallocate = command.WarehouseId != distribution.WarehouseId
            || source != distribution.Source
            || supplierId != distribution.SourceSupplierId;

        Result updateHeaderResult = distribution.UpdateHeader(command.FamilyId, command.WarehouseId, command.DistributionDate, command.Notes, source, supplierId);
        if (updateHeaderResult.IsFailure)
        {
            return updateHeaderResult.Error;
        }


        if (reallocate)
        {
            List<DistributionItem> items = await db.DistributionItems.Where(i => i.DistributionId == distribution.Id).ToListAsync(ct);
            if (items.Count > 0)
            {
                Result reallocation = await DistributionReallocator.ReallocateAsync(
                    db, warehouseContext, distribution, items, OrganizationCalendar.Today(timeProvider), ct);
                if (reallocation.IsFailure)
                {
                    return reallocation;
                }

                distribution.MarkLinesChanged();
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
