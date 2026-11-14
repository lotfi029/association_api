using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.WriteOffs;

/// <summary>KV2 (BRD KM-4, R9): <c>KMW_</c>, Draft → Confirmed (a V3 SA on the kitchen store) or Cancelled. It may reference a
/// line - then it counts as that line's waste (§12.3).</summary>
internal sealed class MaterialWriteOff : Entity, IAuditable, IKitchenScoped
{
    private MaterialWriteOff()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }
    public Guid SeasonId { get; private set; }
    public Guid? LineId { get; private set; }
    public MaterialWriteOffReason Reason { get; private set; }
    public string? Notes { get; private set; }
    public DocumentStatus Status { get; private set; }
    public Guid? SaDocumentId { get; private set; }
    public string? SaDocumentNumber { get; private set; }
    public Guid? ConfirmedByEmployeeId { get; private set; }
    public DateTime? ConfirmedAtUtc { get; private set; }

    public static Result<MaterialWriteOff> Create(string number, Guid kitchenId, Guid seasonId, Guid? lineId, MaterialWriteOffReason reason, string? notes)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (kitchenId == Guid.Empty || seasonId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(reason))
        {
            return DomainErrors.ValueInvalid;
        }

        return new MaterialWriteOff
        {
            Number = number,
            KitchenId = kitchenId,
            SeasonId = seasonId,
            LineId = lineId,
            Reason = reason,
            Status = DocumentStatus.Draft,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
        };
    }

    public Result Confirm(Guid saId, string saNumber, Guid? employeeId, DateTime nowUtc)
    {
        if (Status != DocumentStatus.Draft)
        {
            return MaterialWriteOffErrors.NotDraft;
        }

        SaDocumentId = saId;
        SaDocumentNumber = saNumber;
        ConfirmedByEmployeeId = employeeId;
        ConfirmedAtUtc = nowUtc;
        Status = DocumentStatus.Confirmed;
        return Result.Success();
    }

    public Result Cancel()
    {
        if (Status != DocumentStatus.Draft)
        {
            return MaterialWriteOffErrors.NotDraft;
        }

        Status = DocumentStatus.Cancelled;
        return Result.Success();
    }
}

/// <summary>KV2: one item of a write-off (stock unit).</summary>
internal sealed class MaterialWriteOffLine : Entity
{
    private MaterialWriteOffLine()
    {
    }

    public Guid WriteOffId { get; private set; }
    public Guid ItemId { get; private set; }
    public decimal Qty { get; private set; }
    public decimal? Value { get; private set; }

    public static Result<MaterialWriteOffLine> Create(Guid writeOffId, Guid itemId, decimal qty)
    {
        if (writeOffId == Guid.Empty || itemId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return qty <= 0 ? DomainErrors.ValueOutOfRange : new MaterialWriteOffLine { WriteOffId = writeOffId, ItemId = itemId, Qty = qty };
    }

    public void SetValue(decimal value) => Value = decimal.Round(value, 2);
}
