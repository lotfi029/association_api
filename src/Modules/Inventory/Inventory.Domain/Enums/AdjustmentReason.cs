namespace Inventory.Domain.Enums;

/// <summary>FR-ADJ-002. <see cref="Other"/> requires free text in the entity's ReasonText
/// column.</summary>
internal enum AdjustmentReason : byte
{
    Damaged = 1,
    Lost = 2,
    Expired = 3,
    PhysicalCountDifference = 4,
    DataEntryError = 5,
    TransitLoss = 6,
    Other = 7,
}
