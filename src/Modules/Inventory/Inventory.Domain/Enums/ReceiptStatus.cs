namespace Inventory.Domain.Enums;

/// <summary>FR-RCV-004. Only a Confirmed receipt affects stock; Confirmed is not editable;
/// Cancelled is terminal.</summary>
internal enum ReceiptStatus : byte
{
    Draft = 1,
    Confirmed = 2,
    Cancelled = 3,
}
