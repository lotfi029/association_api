namespace Inventory.Domain.Enums;

/// <summary>FR-TRF-001. Two-step transfer: Dispatched is in transit, belonging to neither
/// warehouse's available stock, until Received.</summary>
internal enum TransferStatus : byte
{
    Draft = 1,
    Dispatched = 2,
    Received = 3,
    Cancelled = 4,
}
