namespace Inventory.Domain.Enums;

/// <summary>KS-A2 (P7).</summary>
internal enum PurchaseOrderStatus : byte
{
    Draft = 1,
    Sent = 2,
    PartiallyReceived = 3,
    Received = 4,
    Cancelled = 5,

    /// <summary>FIX-1 (A1): a PartiallyReceived PO closed with what arrived - the lines keep their received
    /// quantity and nothing more is expected. Not open.</summary>
    ClosedShort = 6,
}
