namespace Inventory.Domain.Enums;

/// <summary>FR-ADJ-003. Only two states - there is no Cancelled state and no
/// Inventory.Adjustments.Cancel permission (FR §15): a Draft above the approval threshold is
/// either Confirmed by a second user or left as a Draft indefinitely.</summary>
internal enum AdjustmentStatus : byte
{
    Draft = 1,
    Confirmed = 2,
}
