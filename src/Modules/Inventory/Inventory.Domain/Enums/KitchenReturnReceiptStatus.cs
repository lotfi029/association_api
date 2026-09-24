namespace Inventory.Domain.Enums;

/// <summary>K6b (D-KIT-17/18). Mirrors Kitchen's own <c>KitchenDeliveryStatus</c> - explicit
/// receive, mandatory reason for a shortfall.</summary>
internal enum KitchenReturnReceiptStatus : byte
{
    Pending = 1,
    Received = 2,
}
