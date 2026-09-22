using SharedKernel;

namespace Inventory.Domain.Receiving;

/// <summary>FR-RCV-002. <see cref="BatchNumber"/>/<see cref="ExpiryDate"/> describe the batch a
/// line confirms into (creating or matching one, N6) - not a foreign key to
/// <c>ProductBatch</c> itself, since a draft line has no batch yet.</summary>
internal sealed class StockReceiptItem : Entity, IAuditable
{
    private StockReceiptItem()
    {
    }

    private StockReceiptItem(Guid receiptId, Guid productId, decimal quantity, string? batchNumber, DateOnly? expiryDate, decimal? unitValue, string? notes)
    {
        ReceiptId = receiptId;
        ProductId = productId;
        Quantity = quantity;
        BatchNumber = batchNumber;
        ExpiryDate = expiryDate;
        UnitValue = unitValue;
        Notes = notes;
    }

    public Guid ReceiptId { get; private set; }
    public Guid ProductId { get; private set; }
    public decimal Quantity { get; private set; }
    public string? BatchNumber { get; private set; }
    public DateOnly? ExpiryDate { get; private set; }
    public decimal? UnitValue { get; private set; }
    public string? Notes { get; private set; }

    public static StockReceiptItem Create(Guid receiptId, Guid productId, decimal quantity, string? batchNumber, DateOnly? expiryDate, decimal? unitValue, string? notes)
    {
        if (receiptId == Guid.Empty)
        {
            throw new ArgumentException("Receipt id is required.", nameof(receiptId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be positive.");
        }

        return new StockReceiptItem(receiptId, productId, quantity, batchNumber, expiryDate, unitValue, notes);
    }

    /// <summary>FR-RCV-004: a Draft line is freely editable - the handler checks the parent
    /// receipt's own <c>Status</c> before calling this.</summary>
    public void Update(decimal quantity, string? batchNumber, DateOnly? expiryDate, decimal? unitValue, string? notes)
    {
        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be positive.");
        }

        Quantity = quantity;
        BatchNumber = batchNumber;
        ExpiryDate = expiryDate;
        UnitValue = unitValue;
        Notes = notes;
    }
}
