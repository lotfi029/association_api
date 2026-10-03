namespace Inventory.Domain.Enums;

/// <summary>FR-ADJ-003. FR §15 named only Draft and Confirmed, and no <c>Inventory.Adjustments.Cancel</c>
/// permission. <b>RV3 (INV-F6, review decision 4):</b> a Draft can now be discarded (Cancelled) -
/// an abandoned Draft otherwise locked its warehouse's kitchen link forever. Still no Cancel
/// permission: discarding a Draft is gated like editing it (<c>Adjustments.Create</c>, the N8
/// asymmetry), and a Confirmed adjustment still cannot be cancelled.</summary>
internal enum AdjustmentStatus : byte
{
    Draft = 1,
    Confirmed = 2,

    /// <summary>RV3 (INV-F6): a discarded Draft - status only, nothing was ever counted into stock.</summary>
    Cancelled = 3,
}
