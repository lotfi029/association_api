namespace Kitchen.Domain.Enums;

/// <summary>Shared 3-state lifecycle for the simplest documents (<c>MaterialWriteOff</c>,
/// <c>KitchenMaterialReturn</c>) - Draft, then a terminal Confirmed or Cancelled, matching
/// Inventory's own <c>StockReturn</c> shape.</summary>
internal enum DocumentStatus : byte
{
    Draft = 1,
    Confirmed = 2,
    Cancelled = 3,
}
