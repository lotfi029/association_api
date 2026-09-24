namespace Inventory.Domain.Stock;

/// <summary>
/// The live on-hand quantity row (design doc §7, BR-INV-005). Composite key
/// <c>(ProductId, WarehouseId, BatchId)</c> - no surrogate Id, no <c>IsActive</c>, no audit
/// tracking, matching WBF's own shape exactly (confirmed by reading the source directly: plain
/// class, no <c>Entity</c>, no <c>IAuditable</c>). The only writer of this table is the stock
/// engine (N4), never a handler directly. <c>CHECK (quantity &gt;= 0)</c> is the last of three
/// backstops (N1's own migration); the first two - the validating read and the conditional
/// decrement statement - are N4's job.
/// </summary>
internal sealed class Stock
{
    private Stock()
    {
    }

    private Stock(Guid productId, Guid warehouseId, Guid batchId, decimal quantity)
    {
        ProductId = productId;
        WarehouseId = warehouseId;
        BatchId = batchId;
        Quantity = quantity;
    }

    public Guid ProductId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public Guid BatchId { get; private set; }
    public decimal Quantity { get; private set; }

    public static Stock Create(Guid productId, Guid warehouseId, Guid batchId, decimal quantity)
    {
        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        if (batchId == Guid.Empty)
        {
            throw new ArgumentException("Batch id is required.", nameof(batchId));
        }

        if (quantity < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity cannot be negative.");
        }

        return new Stock(productId, warehouseId, batchId, quantity);
    }
}
