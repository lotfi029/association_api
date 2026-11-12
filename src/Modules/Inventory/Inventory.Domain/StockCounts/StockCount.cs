using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.StockCounts;

/// <summary>
/// INV2 plan §2.6: a stock count (a periodic count, a loss/damage count, or an opening balance) in one warehouse.
/// Replaces the old StockAdjustment (S5 migrates every adjustment here with the same Id and number, reason mapped one
/// to one - P5). Draft → Submitted → Cancelled; only a Draft is soft-deleted. Employee ids are bare Guids into Hr.
/// </summary>
internal sealed class StockCount : Entity, IAuditable
{
    public const int NumberMaxLength = 30;

    private StockCount()
    {
    }

    private StockCount(string number, Guid warehouseId, DateOnly countDate, bool isOpening, CountReason reason, Guid createdBy)
    {
        Number = number;
        WarehouseId = warehouseId;
        CountDate = countDate;
        IsOpening = isOpening;
        Reason = reason;
        Status = StockCountStatus.Draft;
        CreatedByEmployeeId = createdBy;
    }

    public string Number { get; private set; } = null!;
    public Guid WarehouseId { get; private set; }
    public DateOnly CountDate { get; private set; }
    public bool IsOpening { get; private set; }
    public CountReason Reason { get; private set; }
    public string? ReasonText { get; private set; }
    public StockCountStatus Status { get; private set; }
    public string? Notes { get; private set; }
    public Guid CreatedByEmployeeId { get; private set; }
    public Guid? SubmittedByEmployeeId { get; private set; }
    public DateTime? SubmittedAtUtc { get; private set; }
    public Guid? CancelledByEmployeeId { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }
    public string? CancelReason { get; private set; }

    public static Result<StockCount> Create(
        string number, Guid warehouseId, DateOnly countDate, bool isOpening, CountReason reason, string? reasonText, string? notes,
        Guid createdBy)
    {
        if (DomainErrors.Blank(number) || number.Length > NumberMaxLength)
        {
            return DomainErrors.NumberRequired;
        }

        if (warehouseId == Guid.Empty || createdBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        // INV2 review F6: the opening flag and the Opening reason go together; the text rule reads the effective reason.
        CountReason effective = isOpening ? CountReason.Opening : reason;
        if (!isOpening && reason == CountReason.Opening)
        {
            return StockCountErrors.OpeningReasonOnly;
        }

        if (effective == CountReason.Other && DomainErrors.Blank(reasonText))
        {
            return StockCountErrors.ReasonTextRequired;
        }

        return new StockCount(number, warehouseId, countDate, isOpening, effective, createdBy)
        {
            ReasonText = string.IsNullOrWhiteSpace(reasonText) ? null : reasonText.Trim(),
            Notes = notes,
        };
    }

    public Result UpdateHeader(DateOnly countDate, CountReason reason, string? reasonText, string? notes)
    {
        if (Status != StockCountStatus.Draft)
        {
            return StockCountErrors.NotDraft;
        }

        CountReason effective = IsOpening ? CountReason.Opening : reason;
        if (!IsOpening && reason == CountReason.Opening)
        {
            return StockCountErrors.OpeningReasonOnly;
        }

        if (effective == CountReason.Other && DomainErrors.Blank(reasonText))
        {
            return StockCountErrors.ReasonTextRequired;
        }

        CountDate = countDate;
        Reason = effective;
        ReasonText = string.IsNullOrWhiteSpace(reasonText) ? null : reasonText.Trim();
        Notes = notes;
        Touch();
        return Result.Success();
    }

    public void MarkLinesChanged() => Touch();

    public Result Submit(Guid employeeId, DateTime nowUtc)
    {
        if (Status != StockCountStatus.Draft)
        {
            return StockCountErrors.NotDraft;
        }

        Status = StockCountStatus.Submitted;
        SubmittedByEmployeeId = employeeId;
        SubmittedAtUtc = nowUtc;
        return Result.Success();
    }

    public Result Cancel(Guid employeeId, string reason, DateTime nowUtc)
    {
        if (Status != StockCountStatus.Submitted)
        {
            return StockCountErrors.NotSubmitted;
        }

        if (DomainErrors.Blank(reason))
        {
            return StockEntryErrors.CancelReasonRequired;
        }

        Status = StockCountStatus.Cancelled;
        CancelledByEmployeeId = employeeId;
        CancelledAtUtc = nowUtc;
        CancelReason = reason.Trim();
        return Result.Success();
    }

    /// <summary>A Draft count is discarded (soft delete, BR-007).</summary>
    public Result Delete()
    {
        if (Status != StockCountStatus.Draft)
        {
            return StockCountErrors.NotDraft;
        }

        SetActive(false);
        return Result.Success();
    }
}

/// <summary>INV2 plan §2.1: one row of a count. Tracked products are counted per batch; an untracked product is one row
/// with a null <see cref="BatchId"/>, summed across its implicit batches (INV-FIX-2/C5(b)). The opening-only fields give
/// a new batch its value, supplier, number and expiry.</summary>
internal sealed class StockCountItem : Entity, IAuditable
{
    private StockCountItem()
    {
    }

    private StockCountItem(Guid countId, Guid productId, Guid? batchId, decimal systemQuantity, Guid unitOfMeasureId)
    {
        CountId = countId;
        ProductId = productId;
        BatchId = batchId;
        UnitOfMeasureId = unitOfMeasureId;
        SystemQuantity = systemQuantity;
    }

    public Guid CountId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? BatchId { get; private set; }

    /// <summary>UOM: the unit of this row (its batch's; for an untracked product, the unit whose implicit batches the row
    /// sums). A row is (product, batch, unit).</summary>
    public Guid UnitOfMeasureId { get; private set; }

    public decimal SystemQuantity { get; private set; }
    public decimal? CountedQuantity { get; private set; }

    /// <summary>RVF: who last entered the counted quantity - the second-confirmer rule blocks them as well as the creator.</summary>
    public Guid? EnteredByEmployeeId { get; private set; }

    public decimal? UnitValue { get; private set; }
    public Guid? SupplierId { get; private set; }
    public string? BatchNumber { get; private set; }
    public DateOnly? ExpiryDate { get; private set; }

    /// <summary>The difference this row posts at submit (zero while not counted).</summary>
    public decimal Difference => CountedQuantity is { } counted ? counted - SystemQuantity : 0m;

    public static Result<StockCountItem> Create(Guid countId, Guid productId, Guid? batchId, decimal systemQuantity, decimal? countedQuantity, Guid unitOfMeasureId)
    {
        if (countId == Guid.Empty || productId == Guid.Empty || unitOfMeasureId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (systemQuantity < 0 || countedQuantity is < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new StockCountItem(countId, productId, batchId, systemQuantity, unitOfMeasureId) { CountedQuantity = countedQuantity };
    }

    public Result SetCounted(decimal? countedQuantity, Guid? enteredBy = null)
    {
        if (countedQuantity is < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (countedQuantity != CountedQuantity && enteredBy is Guid by)
        {
            EnteredByEmployeeId = by;
        }

        CountedQuantity = countedQuantity;
        return Result.Success();
    }

    /// <summary>Opening counts only: the attributes a newly created batch takes.</summary>
    public Result SetOpening(decimal? unitValue, Guid? supplierId, string? batchNumber, DateOnly? expiryDate)
    {
        if (unitValue is < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        UnitValue = unitValue;
        SupplierId = supplierId;
        BatchNumber = string.IsNullOrWhiteSpace(batchNumber) ? null : batchNumber.Trim();
        ExpiryDate = expiryDate;
        return Result.Success();
    }

    /// <summary>Submit (stale-snapshot refresh is never silent: this is only used when the count re-reads a row the same
    /// way the old adjustment did on add).</summary>
    public void SetSystem(decimal systemQuantity) => SystemQuantity = systemQuantity;
}
