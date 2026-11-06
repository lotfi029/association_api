using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Infrastructure.Lendings;

/// <summary>What a unit change sets. A null field is left as it is; <see cref="SetWarehouse"/> decides whether
/// <see cref="WarehouseId"/> is written (null is a real value: the unit left every warehouse).</summary>
internal sealed record UnitChange(
    LendableUnitStatus Status, UnitCondition? Condition = null, bool SetWarehouse = false, Guid? WarehouseId = null,
    int TimesLentDelta = 0, bool Found = false);

/// <summary>The event row's context: who, why and which document.</summary>
internal sealed record UnitEventContext(
    UnitEventType Type, DateTime AtUtc, Guid? ByEmployeeId, string? Note = null, Guid? FamilyId = null, Guid? BeneficiaryId = null,
    string? DocumentType = null, Guid? DocumentId = null, string? DocumentNumber = null);

/// <summary>A unit's values after a change - for the caller's own follow-up (stock rows, the outbox payload).</summary>
internal sealed record UnitSnapshot(
    Guid Id, string UnitNumber, Guid ProductId, Guid BatchId, Guid? SupplierId, Guid? WarehouseIdBefore, Guid? WarehouseId,
    LendableUnitStatus StatusBefore, LendableUnitStatus Status, UnitCondition ConditionBefore, UnitCondition Condition, decimal? UnitValue);

/// <summary>
/// LR (plan §5 "Units", ERD §3, owner review R5): <b>the only writer of <c>inv."LendableUnits"</c></b>. Every create and
/// every status / condition / warehouse change goes through here and appends exactly one <see cref="LendableUnitEvent"/>
/// in the caller's transaction (the command decorator owns it). <see cref="ChangeAsync"/> locks the row
/// (<c>FOR UPDATE</c>), checks the expected status and the transition table, then compare-and-sets with
/// <c>ExecuteUpdate … WHERE Status = @old</c>; 0 rows → 409 <c>LendableUnit.StatusChanged</c>. Two concurrent handovers of
/// one unit therefore serialise on the row lock and the second one reads OnLoan and gets the 409.
/// <para><b>AMS0002-exempt (non-handler list):</b> every caller has already scope-checked the warehouse (or the lending)
/// the unit belongs to; this class only applies the change - the <c>StockEngine</c> relationship.</para>
/// </summary>
internal static class LendableUnitWriter
{
#pragma warning disable AMS0002 // engine primitive - the caller already scope-checked the unit's warehouse or lending; see class doc
    /// <summary>Adds a new unit (status Available) and its Received / Registered event. A serial is unique per product among
    /// units that are not Voided (also the partial unique index).</summary>
    public static async Task<Result<LendableUnit>> CreateAsync(InventoryDbContext db, LendableUnit unit, UnitEventContext context, CancellationToken ct)
    {
        if (unit.SerialNumber is { } serial
            && (await db.LendableUnits.AnyAsync(u => u.ProductId == unit.ProductId && u.SerialNumber == serial && u.Status != LendableUnitStatus.Voided, ct)
                || db.LendableUnits.Local.Any(u => u.ProductId == unit.ProductId && u.SerialNumber == serial && u.Id != unit.Id)))
        {
            return LendableUnitErrors.SerialTaken;
        }

        db.LendableUnits.Add(unit);
        Result<LendableUnitEvent> recorded = LendableUnitEvent.Record(
            unit.Id, context.AtUtc, context.Type, null, unit.Status, null, unit.Condition, null, unit.WarehouseId,
            context.FamilyId, context.BeneficiaryId, context.DocumentType, context.DocumentId, context.DocumentNumber, context.Note,
            context.ByEmployeeId);
        if (recorded.IsFailure)
        {
            return recorded.Error;
        }

        db.LendableUnitEvents.Add(recorded.Value!);
        return unit;
    }

    public static async Task<Result<UnitSnapshot>> ChangeAsync(
        InventoryDbContext db, Guid unitId, LendableUnitStatus expected, UnitChange change, UnitEventContext context, CancellationToken ct)
    {
        LendableUnit? current = await db.LendableUnits
            .FromSqlInterpolated($"SELECT *, xmin FROM inv.\"LendableUnits\" WHERE \"Id\" = {unitId} FOR UPDATE")
            .AsNoTracking()
            .FirstOrDefaultAsync(ct);
        if (current is null)
        {
            return LendableUnitErrors.NotFound;
        }

        if (current.Status != expected)
        {
            return LendableUnitErrors.StatusChanged;
        }

        if (!LendableUnitTransitions.IsAllowed(current.Status, change.Status)
            && !(change.Found && LendableUnitTransitions.IsAllowedFound(current.Status, change.Status)))
        {
            return LendableUnitErrors.InvalidTransition;
        }

        Guid? warehouseAfter = change.SetWarehouse ? change.WarehouseId : current.WarehouseId;
        if (!LendableUnitTransitions.WarehouseFits(change.Status, warehouseAfter))
        {
            return LendableUnitErrors.InvalidTransition;
        }

        UnitCondition conditionAfter = change.Condition ?? current.Condition;
        LendableUnitStatus statusAfter = change.Status;
        int delta = change.TimesLentDelta;
        bool isActive = statusAfter != LendableUnitStatus.Voided;

        int rows = await db.LendableUnits
            .Where(u => u.Id == unitId && u.Status == expected)
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(u => u.Status, statusAfter)
                    .SetProperty(u => u.Condition, conditionAfter)
                    .SetProperty(u => u.WarehouseId, warehouseAfter)
                    .SetProperty(u => u.TimesLent, u => u.TimesLent + delta)
                    .SetProperty(u => u.IsActive, isActive)
                    .SetProperty(u => u.UpdatedAtUtc, context.AtUtc),
                ct);
        if (rows == 0)
        {
            return LendableUnitErrors.StatusChanged;
        }

        Result<LendableUnitEvent> recorded = LendableUnitEvent.Record(
            unitId, context.AtUtc, context.Type, current.Status, statusAfter, current.Condition, conditionAfter,
            current.WarehouseId, warehouseAfter, context.FamilyId, context.BeneficiaryId, context.DocumentType, context.DocumentId,
            context.DocumentNumber, context.Note, context.ByEmployeeId);
        if (recorded.IsFailure)
        {
            return recorded.Error;
        }

        db.LendableUnitEvents.Add(recorded.Value!);
        return new UnitSnapshot(
            current.Id, current.UnitNumber, current.ProductId, current.BatchId, current.SupplierId, current.WarehouseId, warehouseAfter,
            current.Status, statusAfter, current.Condition, conditionAfter, current.UnitValue);
    }
#pragma warning restore AMS0002

    /// <summary>The next <c>AST_000001</c> number (gaps allowed - plan §2.5).</summary>
    public static Task<string> NextUnitNumberAsync(InventoryDbContext db, CancellationToken ct) =>
        DocumentNumbering.NextAsync(db, "ast_seq", "AST", 6, ct);
}
