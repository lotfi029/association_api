namespace Kitchen.Domain.Stock;

/// <summary>
/// Plan §1, key amended by R6 (owner review). PK is <c>(KitchenId, ProductId, SourceBatchId,
/// WarehouseId)</c> - lots from different warehouses never merge into one row, so a material
/// return line can name exactly one stock row and cap its own quantity by that row's balance alone
/// (no received-minus-returned history arithmetic needed). <see cref="FirstReceivedOn"/> (K0
/// disagreement 4) is the FEFO tie-break: set once, on insert, and never touched by the
/// <c>ON CONFLICT</c> upsert (<c>KitchenStockEngine.IncrementAsync</c>).
/// <para>No <c>SharedKernel.Entity</c> base - a composite-key row with no independent identity,
/// matching <c>Inventory.Domain.Stock.Stock</c>'s own shape exactly.</para>
/// </summary>
internal sealed class KitchenStock
{
    private KitchenStock()
    {
    }

    private KitchenStock(
        Guid kitchenId, Guid productId, Guid sourceBatchId, Guid warehouseId,
        string? batchNumber, DateOnly? expiryDate, decimal? unitValue, decimal quantity, DateOnly firstReceivedOn)
    {
        KitchenId = kitchenId;
        ProductId = productId;
        SourceBatchId = sourceBatchId;
        WarehouseId = warehouseId;
        BatchNumber = batchNumber;
        ExpiryDate = expiryDate;
        UnitValue = unitValue;
        Quantity = quantity;
        FirstReceivedOn = firstReceivedOn;
    }

    public Guid KitchenId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid SourceBatchId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public string? BatchNumber { get; private set; }
    public DateOnly? ExpiryDate { get; private set; }
    public decimal? UnitValue { get; private set; }
    public decimal Quantity { get; private set; }
    public DateOnly FirstReceivedOn { get; private set; }

    /// <summary>Only <c>KitchenStockEngine</c> (a raw-SQL upsert, K6) ever creates a row - this
    /// factory exists for that engine's own <c>ExecuteSqlInterpolatedAsync</c> parameter shaping
    /// and for read-side materialization, never for a handler to <c>Add</c> directly.</summary>
    public static KitchenStock Create(
        Guid kitchenId, Guid productId, Guid sourceBatchId, Guid warehouseId,
        string? batchNumber, DateOnly? expiryDate, decimal? unitValue, decimal quantity, DateOnly firstReceivedOn)
    {
        if (kitchenId == Guid.Empty)
        {
            throw new ArgumentException("Kitchen id is required.", nameof(kitchenId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (sourceBatchId == Guid.Empty)
        {
            throw new ArgumentException("Source batch id is required.", nameof(sourceBatchId));
        }

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        if (quantity < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity cannot be negative.");
        }

        return new KitchenStock(kitchenId, productId, sourceBatchId, warehouseId, batchNumber, expiryDate, unitValue, quantity, firstReceivedOn);
    }
}
