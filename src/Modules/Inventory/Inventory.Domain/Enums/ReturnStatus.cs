namespace Inventory.Domain.Enums;

/// <summary>FR-RET-001. Same shape as <see cref="ReceiptStatus"/>: only Confirmed affects
/// stock.</summary>
internal enum ReturnStatus : byte
{
    Draft = 1,
    Confirmed = 2,
    Cancelled = 3,
}
