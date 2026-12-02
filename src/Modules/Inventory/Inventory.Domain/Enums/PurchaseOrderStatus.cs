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

    /// <summary>KD-3: a kitchen-raised order approved by the kitchen manager, waiting for the finance approval (the send).
    /// Between Draft and Sent; open, not editable.</summary>
    KitchenApproved = 7,
}
