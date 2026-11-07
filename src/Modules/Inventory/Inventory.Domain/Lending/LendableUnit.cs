using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Lending;

/// <summary>
/// LR (plan §4.2, D1): one physical lendable item («جهاز»), <c>AST_000001</c>. Its status, condition and warehouse change
/// ONLY through <c>LendableUnitWriter</c> (Infrastructure), which locks the row, compare-and-sets the old status and
/// appends one <see cref="LendableUnitEvent"/> in the same transaction (owner review R5). This class therefore has no
/// state-changing methods besides <see cref="Create"/> - the writer's set-based update is the only path. Not
/// <c>IAuditable</c>: the event table is the unit's history.
/// <para><see cref="WarehouseId"/> is null while OnLoan (R8 CHECK), and for a lost unit pending retirement.</para>
/// </summary>
internal sealed class LendableUnit : Entity
{
    private LendableUnit()
    {
    }

    public string UnitNumber { get; private set; } = null!;
    public Guid ProductId { get; private set; }
    public Guid BatchId { get; private set; }

    /// <summary>The donor (batch → supplier), denormalised for sponsor queries; null = unattributed.</summary>
    public Guid? SupplierId { get; private set; }

    public Guid? WarehouseId { get; private set; }
    public string? SerialNumber { get; private set; }
    public LendableUnitStatus Status { get; private set; }
    public UnitCondition Condition { get; private set; }
    public DateOnly AcquiredOn { get; private set; }
    public decimal? UnitValue { get; private set; }

    /// <summary>Null for a unit registered from existing stock.</summary>
    public Guid? SourceReceiptId { get; private set; }

    /// <summary>INV2 §2.1: the StockEntry (Receipt) that brought this unit in (backfilled from <see cref="SourceReceiptId"/>
    /// by the S5 migration).</summary>
    public Guid? SourceEntryId { get; private set; }

    public void LinkSourceEntry(Guid entryId) => SourceEntryId = entryId;

    public int TimesLent { get; private set; }
    public string? Notes { get; private set; }

    public static Result<LendableUnit> Create(
        string unitNumber, Guid productId, Guid batchId, Guid? supplierId, Guid warehouseId, string? serialNumber,
        UnitCondition condition, DateOnly acquiredOn, decimal? unitValue, Guid? sourceReceiptId, string? notes)
    {
        if (DomainErrors.Blank(unitNumber))
        {
            return DomainErrors.NumberRequired;
        }

        if (productId == Guid.Empty || batchId == Guid.Empty || warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(condition))
        {
            return DomainErrors.ValueInvalid;
        }

        if (unitValue is < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new LendableUnit
        {
            UnitNumber = unitNumber,
            ProductId = productId,
            BatchId = batchId,
            SupplierId = supplierId,
            WarehouseId = warehouseId,
            SerialNumber = string.IsNullOrWhiteSpace(serialNumber) ? null : serialNumber.Trim(),
            Status = LendableUnitStatus.Available,
            Condition = condition,
            AcquiredOn = acquiredOn,
            UnitValue = unitValue,
            SourceReceiptId = sourceReceiptId,
            Notes = notes,
        };
    }
}

/// <summary>
/// ERD §3 «سجل الجهاز»: one row per change of a unit, written in the same transaction as the change. Insert-only (trigger +
/// <c>REVOKE UPDATE, DELETE</c>, like <c>StockTransactions</c>). Owner review R5: before/after of status, condition and
/// warehouse, so replaying a unit's events from the first gives its current state.
/// </summary>
internal sealed class LendableUnitEvent
{
    private LendableUnitEvent()
    {
    }

    public Guid Id { get; private set; }
    public Guid UnitId { get; private set; }
    public DateTime OccurredAtUtc { get; private set; }
    public UnitEventType EventType { get; private set; }
    public LendableUnitStatus? StatusBefore { get; private set; }
    public LendableUnitStatus StatusAfter { get; private set; }
    public UnitCondition? ConditionBefore { get; private set; }
    public UnitCondition ConditionAfter { get; private set; }
    public Guid? WarehouseIdBefore { get; private set; }

    /// <summary>The warehouse AFTER the event (null while out of any warehouse).</summary>
    public Guid? WarehouseId { get; private set; }

    public Guid? FamilyId { get; private set; }
    public Guid? BeneficiaryId { get; private set; }
    public string? DocumentType { get; private set; }
    public Guid? DocumentId { get; private set; }
    public string? DocumentNumber { get; private set; }
    public string? Note { get; private set; }
    public Guid? ByEmployeeId { get; private set; }

    public static Result<LendableUnitEvent> Record(
        Guid unitId, DateTime occurredAtUtc, UnitEventType eventType,
        LendableUnitStatus? statusBefore, LendableUnitStatus statusAfter,
        UnitCondition? conditionBefore, UnitCondition conditionAfter,
        Guid? warehouseIdBefore, Guid? warehouseIdAfter,
        Guid? familyId, Guid? beneficiaryId, string? documentType, Guid? documentId, string? documentNumber,
        string? note, Guid? byEmployeeId)
    {
        if (unitId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(eventType) || !Enum.IsDefined(statusAfter) || !Enum.IsDefined(conditionAfter))
        {
            return DomainErrors.ValueInvalid;
        }

        return new LendableUnitEvent
        {
            Id = Guid.CreateVersion7(),
            UnitId = unitId,
            OccurredAtUtc = occurredAtUtc,
            EventType = eventType,
            StatusBefore = statusBefore,
            StatusAfter = statusAfter,
            ConditionBefore = conditionBefore,
            ConditionAfter = conditionAfter,
            WarehouseIdBefore = warehouseIdBefore,
            WarehouseId = warehouseIdAfter,
            FamilyId = familyId,
            BeneficiaryId = beneficiaryId,
            DocumentType = documentType,
            DocumentId = documentId,
            DocumentNumber = documentNumber,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            ByEmployeeId = byEmployeeId,
        };
    }
}

/// <summary>Plan §3: the legal status moves of a unit, one table. The writer refuses any other move.</summary>
internal static class LendableUnitTransitions
{
    private static readonly HashSet<(LendableUnitStatus From, LendableUnitStatus To)> Allowed =
    [
        (LendableUnitStatus.Available, LendableUnitStatus.OnLoan),
        (LendableUnitStatus.Available, LendableUnitStatus.UnderMaintenance),
        (LendableUnitStatus.Available, LendableUnitStatus.PendingRetirement),
        (LendableUnitStatus.Available, LendableUnitStatus.Voided),
        (LendableUnitStatus.Available, LendableUnitStatus.Available),
        (LendableUnitStatus.UnderMaintenance, LendableUnitStatus.Available),
        (LendableUnitStatus.UnderMaintenance, LendableUnitStatus.PendingRetirement),
        (LendableUnitStatus.UnderMaintenance, LendableUnitStatus.UnderMaintenance),
        (LendableUnitStatus.OnLoan, LendableUnitStatus.Available),
        (LendableUnitStatus.OnLoan, LendableUnitStatus.UnderMaintenance),
        (LendableUnitStatus.OnLoan, LendableUnitStatus.PendingRetirement),
        (LendableUnitStatus.OnLoan, LendableUnitStatus.OnLoan),
        (LendableUnitStatus.PendingRetirement, LendableUnitStatus.Available),
        (LendableUnitStatus.PendingRetirement, LendableUnitStatus.UnderMaintenance),
        (LendableUnitStatus.PendingRetirement, LendableUnitStatus.Retired),
        (LendableUnitStatus.PendingRetirement, LendableUnitStatus.PendingRetirement),
    ];

    public static bool IsAllowed(LendableUnitStatus from, LendableUnitStatus to) => Allowed.Contains((from, to));

    /// <summary>LR-FIX-1: Retired → Available / UnderMaintenance only through «عُثر عليه» (a lost device found again).</summary>
    public static bool IsAllowedFound(LendableUnitStatus from, LendableUnitStatus to) =>
        from == LendableUnitStatus.Retired && to is LendableUnitStatus.Available or LendableUnitStatus.UnderMaintenance;

    /// <summary>R8: the warehouse rule the CHECK enforces, checked before the write so a bug is a coded error, never a 500.</summary>
    public static bool WarehouseFits(LendableUnitStatus status, Guid? warehouseId) => status switch
    {
        LendableUnitStatus.OnLoan => warehouseId is null,
        LendableUnitStatus.Available or LendableUnitStatus.UnderMaintenance => warehouseId is not null,
        _ => true,
    };
}
