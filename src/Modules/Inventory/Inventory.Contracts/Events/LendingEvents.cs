using BuildingBlocks.Events;

namespace Inventory.Contracts.Events;

// LR (plan §7.1): the lending integration events. Ids and primitives only - NEVER the purpose text or a need category (D15).
// Declared here (the publisher), consumed by Beneficiaries (one FamilyEvent each, need status on handover).
// Never rename, move or shrink these types once shipped - the outbox stores their assembly-qualified name (K0). Only
// adding a nullable property is safe.

/// <summary>A unit as the events name it.</summary>
public sealed record LentUnitRef(Guid UnitId, string UnitNumber, string ProductNameAr);

/// <summary>A lending was handed over (units → OnLoan). <see cref="PeriodType"/>: <c>Fixed</c> | <c>Open</c>.
/// NWF N2: <see cref="NeedId"/> is the need the lending supplies (Beneficiaries completes it); <c>NeedLineId</c> is pre-NWF.</summary>
public sealed record LendingHandedOver(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid LendingId, string Number, Guid FamilyId, Guid? MemberId, Guid? NeedLineId,
    IReadOnlyList<LentUnitRef> Units, DateOnly LentOn, string PeriodType, DateOnly? ExpectedReturnDate, Guid? ByEmployeeId,
    Guid? NeedId = null) : IIntegrationEvent;

/// <summary>D9: <see cref="ChangeType"/>: <c>Extend</c> | <c>ToOpen</c> | <c>SetEndDate</c>.</summary>
public sealed record LendingPeriodChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid LendingId, string Number, Guid FamilyId, string ChangeType, DateOnly? OldDate,
    DateOnly? NewDate, string NewPeriodType, Guid? ByEmployeeId) : IIntegrationEvent;

/// <summary>One line of a return. <see cref="ConditionIn"/> / <see cref="Outcome"/> are enum names; the Arabic words travel
/// too so the timeline sentence needs no Inventory read.</summary>
public sealed record ReturnedLineRef(string UnitNumber, string ProductNameAr, string ConditionIn, string ConditionInAr, string Outcome, int DaysOut);

/// <summary>NWF N2: <see cref="NeedId"/> is the lending's need; <see cref="AllReturned"/> (= <see cref="LendingClosed"/>) says every
/// unit is back, so the need becomes «مُرجَع». Both null on events raised before N2.</summary>
public sealed record LendingItemsReturned(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid LendingId, string LendingNumber, Guid ReturnId, string ReturnNumber, Guid FamilyId,
    DateOnly ReturnedOn, IReadOnlyList<ReturnedLineRef> Lines, bool LendingClosed, DateOnly? ActualEndDate, Guid? ByEmployeeId,
    Guid? NeedId = null, bool? AllReturned = null) : IIntegrationEvent;

/// <summary>A Draft lending was cancelled - no timeline row (nothing was handed over).</summary>
public sealed record LendingCancelled(Guid EventId, DateTimeOffset OccurredAtUtc, Guid LendingId, string Number, Guid FamilyId) : IIntegrationEvent;

/// <summary>A unit lost or damaged on a loan of <see cref="FamilyId"/> was retired. <see cref="Reason"/> is the enum name.</summary>
public sealed record LentUnitRetired(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid UnitId, string UnitNumber, string ProductNameAr, Guid FamilyId, string Reason,
    string RetirementNumber, Guid? LendingId, string? LendingNumber) : IIntegrationEvent;

/// <summary>LR-FIX-1: a unit lost on a loan of <see cref="FamilyId"/> (and retired) was found and came back to a warehouse.
/// Never rename, move or shrink (K0).</summary>
public sealed record LentUnitFound(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid UnitId, string UnitNumber, string ProductNameAr, Guid FamilyId, string RetirementNumber,
    Guid? LendingId, string? LendingNumber) : IIntegrationEvent;

/// <summary>Owner review R6: an open lending followed the surviving household of a merge.</summary>
public sealed record LendingMovedByMerge(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid LendingId, string Number, Guid FromFamilyId, Guid ToFamilyId) : IIntegrationEvent;
