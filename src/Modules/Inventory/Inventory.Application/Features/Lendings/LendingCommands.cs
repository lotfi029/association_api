using System.Globalization;
using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Inventory.Contracts.Lending;
using Inventory.Domain;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using LendingEntity = Inventory.Domain.Lending.Lending;

namespace Inventory.Application.Features.Lendings;

/// <summary>
/// LR (plan §5 "Lending", §7.1 fallback D-L1): the target check of a lending - the household (<c>FamilyLinkGuard</c>, shared
/// advisory key) and the optional member (<c>BeneficiaryLinkGuard</c>). NWF: need lines are gone; a lending names no line.
/// Owner review R3: a suspended household passes with a warning «المستفيد موقوف» - the distributions rule
/// (<c>FamilyLinkGuard</c> refuses only Inactive); an inactive one is refused.
/// </summary>
internal static class LendingTargetGuard
{
    public const string SuspendedWarning = "المستفيد موقوف - راجع الحالة قبل التسليم.";

    public static async Task<Result<IReadOnlyList<string>>> CheckAsync(
        InventoryDbContext db, IFamilyDirectory families, Guid familyId, Guid? beneficiaryId, CancellationToken ct)
    {
        switch (await FamilyLinkGuard.CheckAsync(db, families, familyId, ct))
        {
            case FamilyLinkState.NotFound:
                return LendingErrors.FamilyNotFound;
            case FamilyLinkState.Inactive:
                return LendingErrors.FamilyInactive;
        }

        List<string> warnings = [];
        if ((await families.GetAsync([familyId], ct)).FirstOrDefault() is { IsSuspended: true })
        {
            warnings.Add(SuspendedWarning);
        }

        if (beneficiaryId is { } member)
        {
            switch (await BeneficiaryLinkGuard.CheckAsync(db, families, member, familyId, ct))
            {
                case BeneficiaryLinkState.NotInFamily:
                    return LendingErrors.MemberNotInFamily;
                case BeneficiaryLinkState.Inactive:
                    return LendingErrors.MemberInactive;
            }
        }

        return warnings;
    }
}

internal static class LendingWrites
{
    public static bool IsManager(ICurrentUser user) =>
        user.HasPermission(InventoryPermissions.Lending.Manage); // APPROVALS-REMOVED: Lending.Manage alone

    /// <summary>dd/MM/yyyy, Gregorian, Latin digits (change #9) - never the request culture.</summary>
    public static string Date(DateOnly? date) => date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";

    /// <summary>A unit may be put on this lending: Available, in the lending's warehouse, a lendable product, not Damaged.
    /// <b>AMS0002 (non-handler list):</b> every caller has already scope-checked the lending's warehouse.</summary>
#pragma warning disable AMS0002 // the caller scope-checked the lending's warehouse; one unit's state only
    public static async Task<Result> CheckUnitAsync(InventoryDbContext db, Guid unitId, Guid warehouseId, CancellationToken ct)
    {
        var unit = await db.LendableUnits.Where(u => u.Id == unitId)
            .Join(db.Items, u => u.ProductId, p => p.Id, (u, p) => new { u.Status, u.Condition, u.WarehouseId, p.IsLendable })
            .FirstOrDefaultAsync(ct);
        if (unit is null || unit.Status == LendableUnitStatus.Voided)
        {
            return Result.Failure(LendableUnitErrors.NotFound);
        }

        if (unit.Status != LendableUnitStatus.Available || unit.WarehouseId != warehouseId || !unit.IsLendable)
        {
            return Result.Failure(LendingErrors.UnitNotAvailable);
        }

        return unit.Condition == UnitCondition.Damaged ? Result.Failure(LendingErrors.UnitDamaged) : Result.Success();
    }
#pragma warning restore AMS0002

    public static async Task<Result> EnsureMainWarehouseAsync(InventoryDbContext db, Guid warehouseId, CancellationToken ct) =>
        await db.Warehouses.AnyAsync(w => w.Id == warehouseId && w.IsKitchenStore, ct)
            ? Result.Failure(LendingErrors.NotMainWarehouse)
            : Result.Success();
}

internal sealed class CreateLendingValidator : AbstractValidator<CreateLendingCommand>
{
    public CreateLendingValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Purpose).NotEmpty().WithMessage("سبب الإعارة مطلوب.").MaximumLength(LendingEntity.PurposeMax)
            .Must(p => p?.Trim() != LendingPurpose.Hidden).WithMessage("اكتب سبب الإعارة؛ هذا النص يظهر لمن لا يملك صلاحية البيانات الصحية ولا يُحفظ سببًا.");
        RuleFor(c => c.PeriodType).Must(p => EnumInput.TryParseDefined<LendingPeriodType>(p, out _)).WithMessage("نوع المدة غير صالح.");
        RuleFor(c => c.ReceiverName).NotEmpty().WithMessage("اسم المستلم مطلوب.").MaximumLength(150);
        RuleFor(c => c.ReceiverNationalId).MaximumLength(20);
        RuleFor(c => c.ReceiverPhone).MaximumLength(30);
        RuleFor(c => c.Notes).MaximumLength(1000);
        RuleFor(c => c.UnitIds).Must(u => u is null || u.Count <= 50 && u.Distinct().Count() == u.Count).WithMessage("الأجهزة مكررة أو أكثر من 50.");
    }
}

/// <summary>
/// Inventory.Lending.Manage - a Draft lending (plan §11 wizard steps 1-3). D4b: Fixed needs an expected date on or after the
/// lending date, Open none (400 <c>Lending.InvalidPeriod</c>; the wizard prefills the date from <c>/period-default</c>).
/// D11: main warehouses only, in the caller's write scope. R2: <c>IsHistorical</c> only for a manager (403).
/// </summary>
internal sealed class CreateLendingHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider,
    IFamilyDirectory families) : ICommandHandler<CreateLendingCommand, LendingCreated>
{
    public async Task<Result<LendingCreated>> HandleAsync(CreateLendingCommand command, CancellationToken ct = default)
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

        if (await LendingWrites.EnsureMainWarehouseAsync(db, command.WarehouseId, ct) is { IsFailure: true } main)
        {
            return main.Error;
        }

        if (command.IsHistorical && !LendingWrites.IsManager(currentUser))
        {
            return LendingErrors.HistoricalNotPermitted;
        }

        Result<IReadOnlyList<string>> target = await LendingTargetGuard.CheckAsync(
            db, families, command.FamilyId, command.BeneficiaryId, ct);
        if (target.IsFailure)
        {
            return target.Error;
        }

        EnumInput.TryParseDefined(command.PeriodType, out LendingPeriodType periodType);
        DateOnly lentOn = command.LentOn ?? OrganizationCalendar.Today(timeProvider);
        string number = await DocumentNumbering.NextAsync(db, "lnd_seq", "LND", 6, ct);
        Result<LendingEntity> created = LendingEntity.Create(
            number, command.FamilyId, command.BeneficiaryId, command.WarehouseId, command.Purpose, periodType, lentOn,
            command.ExpectedReturnDate, command.ReceiverName, command.ReceiverNationalId, command.ReceiverPhone, command.IsHistorical,
            command.Notes, Guid.Parse(currentUser.UserId!));
        if (created.IsFailure)
        {
            return created.Error;
        }

        LendingEntity lending = created.Value!;
        db.Lendings.Add(lending);
        foreach (Guid unitId in command.UnitIds ?? [])
        {
            Result unit = await LendingWrites.CheckUnitAsync(db, unitId, lending.WarehouseId, ct);
            if (unit.IsFailure)
            {
                return unit.Error;
            }

            UnitCondition condition = await db.LendableUnits.Where(u => u.Id == unitId).Select(u => u.Condition).FirstAsync(ct);
            db.LendingItems.Add(LendingItem.Create(lending.Id, unitId, condition, null).ValueOrThrow());
        }

        await db.SaveChangesAsync(ct);
        return new LendingCreated(lending.Id, lending.Number, target.Value!);
    }
}

internal sealed class UpdateLendingValidator : AbstractValidator<UpdateLendingCommand>
{
    public UpdateLendingValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Purpose).NotEmpty().WithMessage("سبب الإعارة مطلوب.").MaximumLength(LendingEntity.PurposeMax)
            .Must(p => p?.Trim() != LendingPurpose.Hidden).WithMessage("اكتب سبب الإعارة؛ هذا النص يظهر لمن لا يملك صلاحية البيانات الصحية ولا يُحفظ سببًا.");
        RuleFor(c => c.PeriodType).Must(p => EnumInput.TryParseDefined<LendingPeriodType>(p, out _)).WithMessage("نوع المدة غير صالح.");
        RuleFor(c => c.ReceiverName).NotEmpty().WithMessage("اسم المستلم مطلوب.").MaximumLength(150);
        RuleFor(c => c.ReceiverNationalId).MaximumLength(20); // RVF: the column holds 20 - a longer value was a 500
        RuleFor(c => c.ReceiverPhone).MaximumLength(30);
        RuleFor(c => c.Notes).MaximumLength(1000);
    }
}

/// <summary>Inventory.Lending.Manage - Draft header edit (plan §5: lines and header editable only in Draft).</summary>
internal sealed class UpdateLendingHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, IFamilyDirectory families)
    : ICommandHandler<UpdateLendingCommand, IReadOnlyList<string>>
{
    public async Task<Result<IReadOnlyList<string>>> HandleAsync(UpdateLendingCommand command, CancellationToken ct = default)
    {
        LendingEntity? lending = await db.Lendings.ApplyWarehouseScope(warehouseContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (lending is null)
        {
            return LendingErrors.NotFound;
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, lending.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        if (lending.Status != LendingStatus.Draft)
        {
            return LendingErrors.NotDraft;
        }

        if (lending.NeedId is not null && command.BeneficiaryId != lending.BeneficiaryId)
        {
            return NeedPressErrors.DocumentLocked;
        }

        Result<IReadOnlyList<string>> target = await LendingTargetGuard.CheckAsync(
            db, families, lending.FamilyId, command.BeneficiaryId, ct);
        if (target.IsFailure)
        {
            return target.Error;
        }

        EnumInput.TryParseDefined(command.PeriodType, out LendingPeriodType periodType);
        Result updated = lending.UpdateDraft(
            command.BeneficiaryId, command.Purpose, periodType, command.LentOn ?? lending.LentOn, command.ExpectedReturnDate,
            command.ReceiverName, command.ReceiverNationalId, command.ReceiverPhone, command.Notes);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        await db.SaveChangesAsync(ct);
        return target;
    }
}

/// <summary>Inventory.Lending.Manage - add a unit to a Draft (plan §5: Available, in the lending's warehouse, not Damaged).</summary>
internal sealed class AddLendingItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : ICommandHandler<AddLendingItemCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddLendingItemCommand command, CancellationToken ct = default)
    {
        LendingEntity? lending = await db.Lendings.ApplyWarehouseScope(warehouseContext).FirstOrDefaultAsync(l => l.Id == command.LendingId, ct);
        if (lending is null)
        {
            return LendingErrors.NotFound;
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, lending.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Result active = await WarehouseActiveRule.EnsureActiveAsync(db, lending.WarehouseId, ct); // RVF: never into an inactive warehouse
        if (active.IsFailure)
        {
            return active.Error;
        }

        if (lending.Status != LendingStatus.Draft)
        {
            return LendingErrors.NotDraft;
        }

        if (lending.NeedId is not null)
        {
            return NeedPressErrors.DocumentLocked;
        }

        if (await db.LendingItems.AnyAsync(i => i.LendingId == lending.Id && i.UnitId == command.UnitId, ct))
        {
            return LendingErrors.UnitAlreadyOnLending;
        }

        Result unit = await LendingWrites.CheckUnitAsync(db, command.UnitId, lending.WarehouseId, ct);
        if (unit.IsFailure)
        {
            return unit.Error;
        }

        UnitCondition condition = await db.LendableUnits.Where(u => u.Id == command.UnitId).Select(u => u.Condition).FirstAsync(ct);
        LendingItem item = LendingItem.Create(lending.Id, command.UnitId, condition, command.Notes).ValueOrThrow();
        db.LendingItems.Add(item);
        lending.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return item.Id;
    }
}

/// <summary>Inventory.Lending.Manage - remove a Draft line. A recorded BR-007 exception, the Draft receipt line one: nothing
/// was handed over, so the row is deleted.</summary>
internal sealed class RemoveLendingItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : ICommandHandler<RemoveLendingItemCommand>
{
    public async Task<Result> HandleAsync(RemoveLendingItemCommand command, CancellationToken ct = default)
    {
        LendingItem? item = await db.LendingItems.FirstOrDefaultAsync(i => i.Id == command.ItemId, ct);
        LendingEntity? lending = item is null ? null
            : await db.Lendings.ApplyWarehouseScope(warehouseContext).FirstOrDefaultAsync(l => l.Id == item.LendingId, ct);
        if (item is null || lending is null)
        {
            return Result.Failure(LendingErrors.ItemNotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, lending.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (lending.Status != LendingStatus.Draft)
        {
            return Result.Failure(LendingErrors.NotDraft);
        }

        if (lending.NeedId is not null)
        {
            return Result.Failure(NeedPressErrors.DocumentLocked);
        }

        db.LendingItems.Remove(item);
        lending.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CancelLendingValidator : AbstractValidator<CancelLendingCommand>
{
    public CancelLendingValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الإلغاء مطلوب.").MaximumLength(500);
}

/// <summary>Inventory.Lending.Manage - cancel a Draft (plan §5: only Draft). Its lines close as Cancelled (D-L9).</summary>
internal sealed class CancelLendingHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider) : ICommandHandler<CancelLendingCommand>
{
    public async Task<Result> HandleAsync(CancelLendingCommand command, CancellationToken ct = default)
    {
        LendingEntity? lending = await db.Lendings.ApplyWarehouseScope(warehouseContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (lending is null)
        {
            return Result.Failure(LendingErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, lending.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        Result cancelled = lending.Cancel(command.Reason);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (LendingItem item in await db.LendingItems.Where(i => i.LendingId == lending.Id).ToListAsync(ct))
        {
            item.Close(LendingItemOutcome.Cancelled, null, null, now).ThrowIfFailed();
        }

        db.Outbox().Enqueue(new LendingCancelled(Guid.CreateVersion7(), timeProvider.GetUtcNow(), lending.Id, lending.Number, lending.FamilyId));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>
/// Inventory.Lending.Manage - «مراجعة وتسليم» (plan §5): ONE transaction. Checks: ≥ 1 line, the receiver, the pledge (the
/// <c>Lending.PledgeRequired</c> setting; optional for a historical lending), R2 dates (lentOn ≤ today, ≥ every unit's
/// acquisition date, before today only for a historical lending - LR-FIX-1; a past expected date only for a historical lending), the target again. Then per unit: compare-and-set
/// Available → OnLoan (0 rows → 409 <c>LendableUnit.StatusChanged</c>), stock −1 with a <c>LendingOut</c> ledger row,
/// <c>times_lent + 1</c>, a HandedOver event; finally the outbox <c>LendingHandedOver</c>.
/// </summary>
internal sealed class HandOverLendingHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider,
    IFamilyDirectory families) : ICommandHandler<HandOverLendingCommand>
{
    public async Task<Result> HandleAsync(HandOverLendingCommand command, CancellationToken ct = default)
    {
        LendingEntity? lending = await db.Lendings.ApplyWarehouseScope(warehouseContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (lending is null)
        {
            return Result.Failure(LendingErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, lending.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        Result active = await WarehouseActiveRule.EnsureActiveAsync(db, lending.WarehouseId, ct); // RVF: never into an inactive warehouse
        if (active.IsFailure)
        {
            return active;
        }

        if (lending.Status != LendingStatus.Draft)
        {
            return Result.Failure(LendingErrors.NotDraft);
        }

        List<LendingItem> items = await db.LendingItems.Where(i => i.LendingId == lending.Id).ToListAsync(ct);
        if (items.Count == 0)
        {
            return Result.Failure(LendingErrors.Empty);
        }

        bool pledgeRequired = await InventorySettingsReader.GetBoolAsync(db, SettingKeys.LendingPledgeRequired, false, ct);
        if (pledgeRequired && !lending.IsHistorical && lending.PledgeAttachmentId is null)
        {
            return Result.Failure(LendingErrors.PledgeRequired);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly lentOn = command.LentOn ?? (lending.IsHistorical ? lending.LentOn : today);
        List<Guid> unitIds = [.. items.Select(i => i.UnitId)];
        DateOnly latestAcquired = await db.LendableUnits.Where(u => unitIds.Contains(u.Id)).MaxAsync(u => u.AcquiredOn, ct);
        // LR-FIX-1: a past lending date only for a historical lending (Lending.Manage (APPROVALS-REMOVED) at create).
        if (lentOn > today || lentOn < latestAcquired || lentOn < today && !lending.IsHistorical)
        {
            return Result.Failure(LendingErrors.InvalidLentOn);
        }

        if (!lending.IsHistorical && lending.PeriodType == LendingPeriodType.Fixed && lending.ExpectedReturnDate < today)
        {
            return Result.Failure(LendingErrors.InvalidPeriod);
        }

        Result<IReadOnlyList<string>> target = await LendingTargetGuard.CheckAsync(
            db, families, lending.FamilyId, lending.BeneficiaryId, ct);
        if (target.IsFailure)
        {
            return Result.Failure(target.Error);
        }

        Result handed = await LendingHandOver.ApplyAsync(db, lending, items, lentOn, Guid.Parse(currentUser.UserId!), timeProvider, ct);
        if (handed.IsFailure)
        {
            return handed;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>The hand-over itself, shared by «مراجعة وتسليم» and the NWF «تنفيذ» press (N2, D23): per unit compare-and-set
/// Available → OnLoan, stock −1 (<c>LendingOut</c>), the HandedOver unit event; then the lending → Active and the outbox
/// <c>LendingHandedOver</c>. The caller checked the lending (Draft, scope, pledge, dates, target) and saves.</summary>
internal static class LendingHandOver
{
    public static async Task<Result> ApplyAsync(
        InventoryDbContext db, LendingEntity lending, IReadOnlyList<LendingItem> items, DateOnly lentOn, Guid employeeId,
        TimeProvider timeProvider, CancellationToken ct)
    {
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        List<LentUnitRef> lent = [];
        foreach (LendingItem item in items)
        {
            Result unit = await LendingWrites.CheckUnitAsync(db, item.UnitId, lending.WarehouseId, ct);
            if (unit.IsFailure && unit.Error != LendingErrors.UnitNotAvailable)
            {
                return unit;
            }

            Result<UnitSnapshot> changed = await LendableUnitWriter.ChangeAsync(
                db, item.UnitId, LendableUnitStatus.Available,
                new UnitChange(LendableUnitStatus.OnLoan, SetWarehouse: true, WarehouseId: null, TimesLentDelta: 1),
                new UnitEventContext(
                    UnitEventType.HandedOver, now, employeeId, $"تسليم إلى {lending.ReceiverName}", lending.FamilyId, lending.BeneficiaryId,
                    "Lending", lending.Id, lending.Number),
                ct);
            if (changed.IsFailure)
            {
                return Result.Failure(changed.Error == LendableUnitErrors.InvalidTransition ? LendableUnitErrors.StatusChanged : changed.Error);
            }

            UnitSnapshot snap = changed.Value!;
            if (snap.WarehouseIdBefore != lending.WarehouseId)
            {
                return Result.Failure(LendingErrors.UnitNotAvailable);
            }

            // INV3 (D17/D18): the unit leaves the warehouse - one out-move at the moving-average rate.
            Result moved = await LendingStock.MoveAsync(
                db, VoucherType.LendingOut, lending.Id, lending.Number, lentOn, employeeId, snap.ProductId, lending.WarehouseId, -1, item.Id, now, ct);
            if (moved.IsFailure)
            {
                return moved;
            }

            item.MarkHandedOver(snap.Condition, now);
            string productName = await db.Items.Where(p => p.Id == snap.ProductId).Select(p => p.NameAr).FirstAsync(ct);
            lent.Add(new LentUnitRef(snap.Id, snap.UnitNumber, productName));
        }

        Result handed = lending.HandOver(lentOn, employeeId, now);
        if (handed.IsFailure)
        {
            return handed;
        }

        db.Outbox().Enqueue(new LendingHandedOver(
            Guid.CreateVersion7(), timeProvider.GetUtcNow(), lending.Id, lending.Number, lending.FamilyId, lending.BeneficiaryId,
            NeedLineId: null, lent, lending.LentOn, lending.PeriodType.ToString(), lending.ExpectedReturnDate, employeeId, lending.NeedId));
        return Result.Success();
    }
}

internal sealed class ChangeLendingPeriodValidator : AbstractValidator<ChangeLendingPeriodCommand>
{
    public ChangeLendingPeriodValidator()
    {
        RuleFor(c => c.ChangeType).Must(t => EnumInput.TryParseDefined<PeriodChangeType>(t, out _)).WithMessage("نوع التعديل غير صالح.");
        RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب التعديل مطلوب.").MaximumLength(LendingPeriodChange.ReasonMax);
    }
}

/// <summary>Inventory.Lending.Manage - D9, no approval: Extend (a later date), ToOpen (from Fixed), SetEndDate (on an Open
/// loan, ≥ today). Kept as history (<c>LendingPeriodChanges</c>), one PeriodChanged event per unit out, outbox event.</summary>
internal sealed class ChangeLendingPeriodHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ChangeLendingPeriodCommand>
{
    public async Task<Result> HandleAsync(ChangeLendingPeriodCommand command, CancellationToken ct = default)
    {
        LendingEntity? lending = await db.Lendings.ApplyWarehouseScope(warehouseContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (lending is null)
        {
            return Result.Failure(LendingErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, lending.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        EnumInput.TryParseDefined(command.ChangeType, out PeriodChangeType change);
        (LendingPeriodType oldType, DateOnly? oldDate) = (lending.PeriodType, lending.ExpectedReturnDate);
        Result changed = lending.ChangePeriod(change, command.NewDate, OrganizationCalendar.Today(timeProvider));
        if (changed.IsFailure)
        {
            return changed;
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        db.LendingPeriodChanges.Add(LendingPeriodChange.Record(
            lending.Id, change, oldType, oldDate, lending.PeriodType, lending.ExpectedReturnDate, command.Reason, employeeId, now).ValueOrThrow());

        string text = lending.PeriodType == LendingPeriodType.Open ? "مفتوحة حتى الإرجاع" : $"حتى {LendingWrites.Date(lending.ExpectedReturnDate)}";
        foreach (Guid unitId in await db.LendingItems.Where(i => i.LendingId == lending.Id && i.HandedOverAtUtc != null && i.ClosedAtUtc == null).Select(i => i.UnitId).ToListAsync(ct))
        {
            Result<UnitSnapshot> e = await LendableUnitWriter.ChangeAsync(
                db, unitId, LendableUnitStatus.OnLoan, new UnitChange(LendableUnitStatus.OnLoan),
                new UnitEventContext(UnitEventType.PeriodChanged, now, employeeId, $"{LendingLabels.Ar(change)}: {text} - {command.Reason}",
                    lending.FamilyId, lending.BeneficiaryId, "Lending", lending.Id, lending.Number),
                ct);
            if (e.IsFailure)
            {
                return Result.Failure(e.Error);
            }
        }

        db.Outbox().Enqueue(new LendingPeriodChanged(
            Guid.CreateVersion7(), timeProvider.GetUtcNow(), lending.Id, lending.Number, lending.FamilyId, change.ToString(), oldDate,
            lending.ExpectedReturnDate, lending.PeriodType.ToString(), employeeId));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
