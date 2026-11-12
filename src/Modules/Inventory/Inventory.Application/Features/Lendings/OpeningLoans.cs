using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Inventory.Contracts.Lending;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
using LendingEntity = Inventory.Domain.Lending.Lending;

namespace Inventory.Application.Features.Lendings;

internal sealed class CreateOpeningLendingValidator : AbstractValidator<CreateOpeningLendingCommand>
{
    public CreateOpeningLendingValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.Count).InclusiveBetween(1, 50).WithMessage("عدد الأجهزة من 1 إلى 50.");
        RuleFor(c => c.SerialNumbers).Must((c, s) => s is null || s.Count == 0 || s.Count == c.Count && s.All(x => !string.IsNullOrWhiteSpace(x) && x.Trim().Length <= 100))
            .WithMessage("عدد الأرقام التسلسلية يجب أن يساوي عدد الأجهزة.");
        RuleFor(c => c.Condition).Must(s => EnumInput.TryParseDefined<UnitCondition>(s, out _)).WithMessage("الحالة الفنية غير صالحة.");
        RuleFor(c => c.UnitValue).GreaterThanOrEqualTo(0).When(c => c.UnitValue is not null);
        RuleFor(c => c.Purpose).NotEmpty().WithMessage("سبب الإعارة مطلوب.").MaximumLength(LendingEntity.PurposeMax)
            .Must(p => p?.Trim() != LendingPurpose.Hidden).WithMessage("اكتب سبب الإعارة؛ هذا النص يظهر لمن لا يملك صلاحية البيانات الصحية ولا يُحفظ سببًا.");
        RuleFor(c => c.PeriodType).Must(p => EnumInput.TryParseDefined<LendingPeriodType>(p, out _)).WithMessage("نوع المدة غير صالح.");
        RuleFor(c => c.ReceiverName).NotEmpty().WithMessage("اسم المستلم مطلوب.").MaximumLength(150);
        RuleFor(c => c.ReceiverNationalId).MaximumLength(20);
        RuleFor(c => c.ReceiverPhone).MaximumLength(30);
        RuleFor(c => c.Notes).MaximumLength(1000);
    }
}

/// <summary>
/// LR-FIX-1 «قرض قائم» (owner decision; replaces LR-DEV-Z3's SQL date move): a device that was already with a household when
/// the system started. Lending.Manage + Retirement.Approve (403 <c>Lending.HistoricalNotPermitted</c>). One transaction:
/// the units are created through <see cref="LendableUnitWriter"/> in the lending's warehouse with an <c>OpeningLoan</c> event
/// and handed over at once (Available → OnLoan, warehouse cleared) - <b>no stock row and no ledger row</b>: they never were
/// warehouse stock (D7 stays true at commit; a later return adds +1). The batch is the product's implicit batch for the
/// donor (BatchResolver). The lending is historical and <c>IsOpening</c>, handed over at <c>LentOn</c>, and raises
/// <c>LendingHandedOver</c> like any handover (household timeline, need line).
/// </summary>
internal sealed class CreateOpeningLendingHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider,
    IFamilyDirectory families, INeedLineDirectory needLines, ISupplierDirectory suppliers) : ICommandHandler<CreateOpeningLendingCommand, LendingCreated>
{
    public async Task<Result<LendingCreated>> HandleAsync(CreateOpeningLendingCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Result active = await WarehouseActiveRule.EnsureActiveAsync(db, command.WarehouseId, ct); // RVF: never into an inactive warehouse
        if (active.IsFailure)
        {
            return active.Error;
        }

        if (!LendingWrites.IsManager(currentUser))
        {
            return LendingErrors.HistoricalNotPermitted;
        }

        if (await LendingWrites.EnsureMainWarehouseAsync(db, command.WarehouseId, ct) is { IsFailure: true } main)
        {
            return main.Error;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        if (command.LentOn > today)
        {
            return LendingErrors.InvalidLentOn;
        }

        if ((await LendableStockGap.LockProductAsync(db, command.ProductId, exclusive: false, ct)).Count == 0)
        {
            return ProductErrors.NotFound;
        }

        if (!await db.Products.AnyAsync(p => p.Id == command.ProductId && p.IsLendable, ct))
        {
            return LendableUnitErrors.ProductNotLendable;
        }

        if (command.SupplierId is { } supplierId && (await suppliers.GetAsync([supplierId], ct)).Count == 0)
        {
            return LendingLegacyCodes.SupplierNotFound;
        }

        Result<IReadOnlyList<string>> target = await LendingTargetGuard.CheckAsync(
            db, families, needLines, currentUser, command.FamilyId, command.BeneficiaryId, command.NeedLineId, ct);
        if (target.IsFailure)
        {
            return target.Error;
        }

        EnumInput.TryParseDefined(command.PeriodType, out LendingPeriodType periodType);
        EnumInput.TryParseDefined(command.Condition, out UnitCondition condition);
        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        Result<LendingEntity> created = LendingEntity.Create(
            await DocumentNumbering.NextAsync(db, "lnd_seq", "LND", 6, ct), command.FamilyId, command.BeneficiaryId, command.NeedLineId,
            command.WarehouseId, command.Purpose, periodType, command.LentOn, command.ExpectedReturnDate, command.ReceiverName,
            command.ReceiverNationalId, command.ReceiverPhone, isHistorical: true, command.Notes, employeeId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        LendingEntity lending = created.Value!;
        if (lending.MarkOpening() is { IsFailure: true } opening)
        {
            return opening.Error;
        }

        // UOM: an opening loan is in the product's default unit (a lendable device is counted in units of one).
        Guid? defaultUnit = await db.Products.Where(p => p.Id == command.ProductId).Select(p => p.UnitOfMeasureId).FirstAsync(ct);
        if (defaultUnit is null)
        {
            return ProductErrors.DefaultUnitMissing;
        }

        db.Lendings.Add(lending);
        Domain.Batches.ProductBatch batch = await BatchResolver.GetOrCreateImplicitBatchAsync(
            db, command.ProductId, command.SupplierId, command.UnitValue, defaultUnit.Value, ct);
        string productName = await db.Products.Where(p => p.Id == command.ProductId).Select(p => p.NameAr).FirstAsync(ct);
        List<LentUnitRef> lent = [];
        for (int i = 0; i < command.Count; i++)
        {
            string? serial = command.SerialNumbers is { Count: > 0 } s ? s[i].Trim() : null;
            Result<LendableUnit> unit = LendableUnit.Create(
                await LendableUnitWriter.NextUnitNumberAsync(db, ct), command.ProductId, batch.Id, command.SupplierId, command.WarehouseId, serial,
                condition, command.LentOn, command.UnitValue, null, "قرض قائم عند بدء النظام");
            if (unit.IsFailure)
            {
                return unit.Error;
            }

            Result<LendableUnit> added = await LendableUnitWriter.CreateAsync(
                db, unit.Value!, new UnitEventContext(UnitEventType.OpeningLoan, now, employeeId, "قرض قائم عند بدء النظام", lending.FamilyId,
                    lending.BeneficiaryId, "Lending", lending.Id, lending.Number), ct);
            if (added.IsFailure)
            {
                return added.Error;
            }

            await db.SaveChangesAsync(ct); // the writer's compare-and-set reads the row back FOR UPDATE

            Result<UnitSnapshot> onLoan = await LendableUnitWriter.ChangeAsync(
                db, added.Value!.Id, LendableUnitStatus.Available,
                new UnitChange(LendableUnitStatus.OnLoan, SetWarehouse: true, WarehouseId: null, TimesLentDelta: 1),
                new UnitEventContext(UnitEventType.HandedOver, now, employeeId, $"تسليم إلى {lending.ReceiverName}", lending.FamilyId,
                    lending.BeneficiaryId, "Lending", lending.Id, lending.Number),
                ct);
            if (onLoan.IsFailure)
            {
                return onLoan.Error;
            }

            LendingItem item = LendingItem.Create(lending.Id, added.Value.Id, condition, null).ValueOrThrow();
            item.MarkHandedOver(condition, now);
            db.LendingItems.Add(item);
            lent.Add(new LentUnitRef(added.Value.Id, added.Value.UnitNumber, productName));
        }

        if (lending.HandOver(command.LentOn, employeeId, now) is { IsFailure: true } handed)
        {
            return handed.Error;
        }

        db.Outbox().Enqueue(new LendingHandedOver(
            Guid.CreateVersion7(), timeProvider.GetUtcNow(), lending.Id, lending.Number, lending.FamilyId, lending.BeneficiaryId,
            lending.NeedLineId, lent, lending.LentOn, lending.PeriodType.ToString(), lending.ExpectedReturnDate, employeeId));
        await db.SaveChangesAsync(ct);
        return new LendingCreated(lending.Id, lending.Number, target.Value!);
    }
}
