namespace Inventory.Domain.Enums;

/// <summary>FR-NED-003. Active is eligible to become due; Paused is retained but never due;
/// Completed and Cancelled are both terminal.</summary>
internal enum NeedStatus : byte
{
    Active = 1,
    Paused = 2,
    Completed = 3,
    Cancelled = 4,
}
