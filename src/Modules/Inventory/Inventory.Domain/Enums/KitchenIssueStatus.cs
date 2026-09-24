namespace Inventory.Domain.Enums;

/// <summary>Kitchen K1 (D-KIT-10). Same shape as <see cref="ReturnStatus"/>: only Confirmed
/// affects stock.</summary>
internal enum KitchenIssueStatus : byte
{
    Draft = 1,
    Confirmed = 2,
    Cancelled = 3,
}
