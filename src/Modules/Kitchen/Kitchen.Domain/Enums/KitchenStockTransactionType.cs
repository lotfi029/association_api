namespace Kitchen.Domain.Enums;

/// <summary>Mirrors <c>Inventory.Domain.Enums.StockTransactionType</c>'s own byte-enum shape.
/// <see cref="Returned"/> is K6b's own addition (D-KIT-17), a signed decrement written when a
/// <c>KitchenMaterialReturn</c> confirms.</summary>
internal enum KitchenStockTransactionType : byte
{
    Received = 1,
    TransitLoss = 2,
    Consumed = 3,
    WrittenOff = 4,
    Reversal = 5,
    Returned = 6,
}
