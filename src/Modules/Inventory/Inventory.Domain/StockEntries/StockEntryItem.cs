using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.StockEntries;

/// <summary>
/// INV2 plan §2.1: one row of a <see cref="StockEntry"/>. <see cref="LineNo"/> is the user's line; FEFO split rows share
/// it (<see cref="SplitInto"/>). <see cref="BatchId"/> null in a Draft means "automatic (FEFO)" and is always set after
/// submit. <see cref="BatchNumber"/>/<see cref="ExpiryDate"/>/<see cref="UnitValue"/> are receipt inputs;
/// <see cref="ReceivedQuantity"/> is set by a two-step receive; <see cref="SerialNumbers"/> are a lendable receipt's.
/// </summary>
internal sealed class StockEntryItem : Entity, IAuditable
{
    private StockEntryItem()
    {
    }

    private StockEntryItem(Guid entryId, int lineNo, Guid productId, decimal quantity)
    {
        EntryId = entryId;
        LineNo = lineNo;
        ProductId = productId;
        Quantity = quantity;
    }

    public Guid EntryId { get; private set; }
    public int LineNo { get; private set; }
    public Guid ProductId { get; private set; }
    public decimal Quantity { get; private set; }

    /// <summary>UOM: the unit the line's quantity is in. Null only before the line rules resolve it (the product's default
    /// unit when the caller sent none); always set on a saved line. An allocated batch is of this unit.</summary>
    public Guid? UnitOfMeasureId { get; private set; }

    public Guid? BatchId { get; private set; }
    public bool IsBatchOverridden { get; private set; }
    public string? BatchNumber { get; private set; }
    public DateOnly? ExpiryDate { get; private set; }
    public decimal? UnitValue { get; private set; }
    public decimal? ReceivedQuantity { get; private set; }
    public List<string>? SerialNumbers { get; private set; }
    public string? Notes { get; private set; }

    public static Result<StockEntryItem> Create(
        Guid entryId, int lineNo, Guid productId, decimal quantity, Guid? batchId, bool isBatchOverridden,
        string? batchNumber, DateOnly? expiryDate, decimal? unitValue, IReadOnlyList<string>? serialNumbers, string? notes,
        Guid? unitOfMeasureId = null)
    {
        if (entryId == Guid.Empty || productId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (lineNo < 1 || quantity <= 0 || unitValue is < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        StockEntryItem item = new(entryId, lineNo, productId, quantity)
        {
            BatchId = batchId,
            IsBatchOverridden = isBatchOverridden && batchId is not null,
            BatchNumber = string.IsNullOrWhiteSpace(batchNumber) ? null : batchNumber.Trim(),
            ExpiryDate = expiryDate,
            UnitValue = unitValue,
            Notes = notes,
            UnitOfMeasureId = unitOfMeasureId,
        };
        item.SetSerialNumbers(serialNumbers);
        return item;
    }

    public void SetSerialNumbers(IReadOnlyList<string>? serials) =>
        SerialNumbers = serials is { Count: > 0 } ? serials.Select(s => s.Trim()).ToList() : null;

    /// <summary>UOM: the line rules set the resolved unit (the caller's, the product's default, or the named batch's).</summary>
    public void SetUnit(Guid unitOfMeasureId) => UnitOfMeasureId = unitOfMeasureId;

    /// <summary>Submit: the batch a receipt line matched or created, or the one an issue line was allocated.</summary>
    public void AssignBatch(Guid batchId) => BatchId = batchId;

    /// <summary>Submit (§2.5): FEFO took this line from several batches - this row keeps the first batch and
    /// <paramref name="quantity"/>; the caller adds one <see cref="SplitInto"/> row per further batch.</summary>
    public Result Narrow(Guid batchId, decimal quantity)
    {
        if (quantity <= 0 || quantity > Quantity)
        {
            return DomainErrors.ValueOutOfRange;
        }

        BatchId = batchId;
        Quantity = quantity;
        return Result.Success();
    }

    /// <summary>A further FEFO row of the same user line (same <see cref="LineNo"/>, product and inputs).</summary>
    public Result<StockEntryItem> SplitInto(Guid batchId, decimal quantity)
    {
        if (quantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new StockEntryItem(EntryId, LineNo, ProductId, quantity)
        {
            BatchId = batchId,
            IsBatchOverridden = false,
            UnitValue = UnitValue,
            Notes = Notes,
            UnitOfMeasureId = UnitOfMeasureId,
        };
    }

    /// <summary>A copy for an amendment draft: the user's inputs, never a FEFO-chosen batch.</summary>
    public Result<StockEntryItem> CopyTo(Guid entryId) => Create(
        entryId, LineNo, ProductId, Quantity, IsBatchOverridden ? BatchId : null, IsBatchOverridden, BatchNumber, ExpiryDate,
        UnitValue, SerialNumbers, Notes, UnitOfMeasureId);

    /// <summary>A received quantity (two-step transfer, kitchen return): 0 ≤ received ≤ <see cref="Quantity"/>.</summary>
    public Result Receive(decimal receivedQuantity)
    {
        if (receivedQuantity < 0 || receivedQuantity > Quantity)
        {
            return StockEntryErrors.ReceivedQuantityInvalid;
        }

        ReceivedQuantity = receivedQuantity;
        return Result.Success();
    }
}
