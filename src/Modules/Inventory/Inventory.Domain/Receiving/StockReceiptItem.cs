using Inventory.Domain.Errors;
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

    /// <summary>LR (plan §4.1): optional manufacturer serials of a lendable product's units, one per unit - when given, the
    /// count equals <see cref="Quantity"/> (checked by the handler). Postgres <c>text[]</c>.</summary>
    public List<string>? SerialNumbers { get; private set; }

    public void SetSerialNumbers(IReadOnlyList<string>? serials) =>
        SerialNumbers = serials is null || serials.Count == 0 ? null : [.. serials.Select(s => s.Trim())];

    public static Result<StockReceiptItem> Create(Guid receiptId, Guid productId, decimal quantity, string? batchNumber, DateOnly? expiryDate, decimal? unitValue, string? notes)
    {
        if (receiptId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (productId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (quantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new StockReceiptItem(receiptId, productId, quantity, batchNumber, expiryDate, unitValue, notes);
    }

    /// <summary>FR-RCV-004: a Draft line is freely editable - the handler checks the parent
    /// receipt's own <c>Status</c> before calling this.</summary>
    public Result Update(decimal quantity, string? batchNumber, DateOnly? expiryDate, decimal? unitValue, string? notes)
    {
        if (quantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Quantity = quantity;
        BatchNumber = batchNumber;
        ExpiryDate = expiryDate;
        UnitValue = unitValue;
        Notes = notes;

        return Result.Success();
    }
}
