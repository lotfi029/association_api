namespace Inventory.Domain.Enums;

/// <summary>KS-A2 (P7). PO-6S: six statuses only, the BRD list (Draft, InProgress, PartiallyReceived, Received, Cancelled,
/// ClosedShort); the old KitchenApproved = 7 rows were moved to Draft by migration PO6SStatuses.</summary>
internal enum PurchaseOrderStatus : byte
{
    Draft = 1,

    /// <summary>PO-6S (2026-12-11): «قيد التنفيذ» - started with the supplier, waiting for goods. Was <c>Sent</c> (same value).</summary>
    InProgress = 2,
    PartiallyReceived = 3,
    Received = 4,
    Cancelled = 5,

    /// <summary>FIX-1 (A1): a PartiallyReceived PO closed with what arrived - the lines keep their received
    /// quantity and nothing more is expected. Not open.</summary>
    ClosedShort = 6,
}
