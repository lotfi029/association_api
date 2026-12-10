using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Inventory.Contracts.Lending;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Lendings;

internal sealed class MarkLendableUnitFoundValidator : AbstractValidator<MarkLendableUnitFoundCommand>
{
    public MarkLendableUnitFoundValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Condition).Must(s => EnumInput.TryParseDefined<UnitCondition>(s, out _)).WithMessage("الحالة الفنية غير صالحة.");
        RuleFor(c => c.Note).NotEmpty().WithMessage("الملاحظة مطلوبة.").MaximumLength(500);
    }
}

/// <summary>
/// LR-FIX-1 «عُثر عليه» (owner decision), Inventory.Lending.Manage (APPROVALS-REMOVED, was Retirement.Approve): a unit Retired by an approved request's LOST line is
/// found. It comes back to <c>WarehouseId</c> (a main warehouse in the caller's write scope): Available, or UnderMaintenance
/// when its condition is Damaged; stock +1 (<c>LendingReturn</c> ledger row, the same as a return - D7); a <c>Found</c>
/// event; <c>LentUnitFound</c> for the household's timeline. A unit retired for any other reason is 409
/// <c>LendableUnit.NotLost</c> - retirement stays final. LR-FIX-2: the unit is read through its warehouse scope (404
/// outside) and its product must still be lendable (409 <c>LendableUnit.ProductNotLendable</c>).
/// </summary>
internal sealed class MarkLendableUnitFoundHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<MarkLendableUnitFoundCommand>
{
    public async Task<Result> HandleAsync(MarkLendableUnitFoundCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        Result active = await WarehouseActiveRule.EnsureActiveAsync(db, command.WarehouseId, ct); // RVF: never into an inactive warehouse
        if (active.IsFailure)
        {
            return active;
        }

        if (await db.Warehouses.AnyAsync(w => w.Id == command.WarehouseId && w.IsKitchenStore, ct))
        {
            return Result.Failure(LendingErrors.NotMainWarehouse);
        }

        // LR-FIX-2: the unit itself must be in the caller's scope (a retired unit by its retirement request's warehouse) -
        // 404 outside, never «not lost».
        var unit = await db.LendableUnits.ApplyWarehouseScope(db, warehouseContext)
            .Where(u => u.Id == command.Id && u.Status != LendableUnitStatus.Voided)
            .Select(u => new { u.Status, u.ProductId }).FirstOrDefaultAsync(ct);
        if (unit is null)
        {
            return Result.Failure(LendableUnitErrors.NotFound);
        }

        // LR-FIX-2 (D7): the product row FOR SHARE, and it must still be lendable - a found unit adds stock that only a
        // lendable product's units can stand behind.
        if (!await LendingStock.AnyLendableAsync(db, [unit.ProductId], ct))
        {
            return Result.Failure(LendableUnitErrors.ProductNotLendable);
        }

        (Guid RequestId, string RequestNumber, Guid WarehouseId, Guid FamilyId, Guid LendingId, string LendingNumber)? lost =
            unit.Status == LendableUnitStatus.Retired ? await LostUnits.LastLostAsync(db, command.Id, ct) : null;
        if (lost is not { } source)
        {
            return Result.Failure(LendableUnitErrors.NotLost);
        }

        // The last status-changing event must still be that retirement - a unit found once is not found again.
        LendableUnitEvent? last = await db.LendableUnitEvents.Where(e => e.UnitId == command.Id && e.EventType != UnitEventType.PeriodChanged)
            .OrderByDescending(e => e.OccurredAtUtc).ThenByDescending(e => e.Id).FirstOrDefaultAsync(ct);
        if (last is null || last.EventType != UnitEventType.Retired || last.DocumentId != source.RequestId)
        {
            return Result.Failure(LendableUnitErrors.NotLost);
        }

        EnumInput.TryParseDefined(command.Condition, out UnitCondition condition);
        LendableUnitStatus to = condition == UnitCondition.Damaged ? LendableUnitStatus.UnderMaintenance : LendableUnitStatus.Available;
        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        Result<UnitSnapshot> changed = await LendableUnitWriter.ChangeAsync(
            db, command.Id, LendableUnitStatus.Retired, new UnitChange(to, condition, SetWarehouse: true, WarehouseId: command.WarehouseId, Found: true),
            new UnitEventContext(UnitEventType.Found, now, employeeId, command.Note, source.FamilyId, null, "RetirementRequest", source.RequestId, source.RequestNumber),
            ct);
        if (changed.IsFailure)
        {
            return Result.Failure(changed.Error);
        }

        UnitSnapshot snapshot = changed.Value!;
        Result moved = await LendingStock.MoveAsync(
            db, VoucherType.Found, command.Id, snapshot.UnitNumber, OrganizationCalendar.Today(timeProvider), employeeId,
            snapshot.ProductId, command.WarehouseId, 1, command.Id, now, ct);
        if (moved.IsFailure)
        {
            return moved;
        }

        string productName = await db.Items.Where(p => p.Id == unit.ProductId).Select(p => p.NameAr).FirstAsync(ct);
        db.Outbox().Enqueue(new LentUnitFound(
            Guid.CreateVersion7(), timeProvider.GetUtcNow(), snapshot.Id, snapshot.UnitNumber, productName, source.FamilyId, source.RequestNumber,
            source.LendingId, source.LendingNumber));
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
