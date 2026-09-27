namespace Inventory.Domain.Enums;

/// <summary>KS-A2 (P7).</summary>
internal enum PurchaseOrderStatus : byte
{
    Draft = 1,
    Sent = 2,
    PartiallyReceived = 3,
    Received = 4,
    Cancelled = 5,
}
