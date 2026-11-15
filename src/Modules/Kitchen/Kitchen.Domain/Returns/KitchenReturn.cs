using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Returns;

/// <summary>KV2 (BRD KM-2, D6): <c>KRT_</c>, a V3 transfer from the kitchen store back to a main warehouse, dispatched at
/// confirm (InTransit; the warehouse receives it in Inventory). (a) with <see cref="LineId"/>: subtracted from that line's
/// materials and its issued total; (b) without: reduces only the store's shared stock.</summary>
internal sealed class KitchenReturn : Entity, IAuditable, IKitchenScoped
{
    private KitchenReturn()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }
    public Guid SeasonId { get; private set; }
    public Guid? LineId { get; private set; }
    public Guid TargetWarehouseId { get; private set; }
    public string? Reason { get; private set; }
    public DocumentStatus Status { get; private set; }
    public Guid? TransferDocumentId { get; private set; }
    public string? TransferDocumentNumber { get; private set; }
    public Guid? ConfirmedByEmployeeId { get; private set; }
    public DateTime? ConfirmedAtUtc { get; private set; }

    public static Result<KitchenReturn> Create(string number, Guid kitchenId, Guid seasonId, Guid? lineId, Guid targetWarehouseId, string? reason)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (kitchenId == Guid.Empty || seasonId == Guid.Empty || targetWarehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new KitchenReturn
        {
            Number = number,
            KitchenId = kitchenId,
            SeasonId = seasonId,
            LineId = lineId,
            TargetWarehouseId = targetWarehouseId,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            Status = DocumentStatus.Draft,
        };
    }

    public Result Confirm(Guid transferId, string transferNumber, Guid? employeeId, DateTime nowUtc)
    {
        if (Status != DocumentStatus.Draft)
        {
            return MaterialWriteOffErrors.NotDraft;
        }

        TransferDocumentId = transferId;
        TransferDocumentNumber = transferNumber;
        ConfirmedByEmployeeId = employeeId;
        ConfirmedAtUtc = nowUtc;
        Status = DocumentStatus.Confirmed;
        return Result.Success();
    }
}

/// <summary>KV2: one item of a kitchen return (stock unit).</summary>
internal sealed class KitchenReturnLine : Entity
{
    private KitchenReturnLine()
    {
    }

    public Guid ReturnId { get; private set; }
    public Guid ItemId { get; private set; }
    public decimal Qty { get; private set; }
    public decimal? Value { get; private set; }

    public static Result<KitchenReturnLine> Create(Guid returnId, Guid itemId, decimal qty)
    {
        if (returnId == Guid.Empty || itemId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return qty <= 0 ? DomainErrors.ValueOutOfRange : new KitchenReturnLine { ReturnId = returnId, ItemId = itemId, Qty = qty };
    }

    public void SetValue(decimal value) => Value = decimal.Round(value, 2);
}
