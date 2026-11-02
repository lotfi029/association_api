using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.WriteOffs;

/// <summary>Plan §1. Draft then Confirm (K6) - nothing to reverse once waste is Confirmed
/// (matches <c>Inventory.Domain.Adjustments.StockAdjustment</c>'s own shape). KFIX-1/F12 added a
/// Draft-only <see cref="Cancel"/> for discarding a draft that was never confirmed.</summary>
internal sealed class MaterialWriteOff : Entity, IAuditable, ISeasonStamped
{
    private MaterialWriteOff()
    {
    }

    private MaterialWriteOff(string number, Guid kitchenId, MaterialWriteOffReason reason)
    {
        Number = number;
        KitchenId = kitchenId;
        Reason = reason;
        Status = DocumentStatus.Draft;
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }

    /// <summary>SE-A1 (N3): the kitchen's Active season when this was created (stamped by
    /// <c>KitchenDbContext</c>); null only for rows the backfill could not place.</summary>
    public Guid? SeasonId { get; private set; }

    public void StampSeason(Guid seasonId) => SeasonId = seasonId;
    public MaterialWriteOffReason Reason { get; private set; }
    public DocumentStatus Status { get; private set; }
    public Guid? ConfirmedByEmployeeId { get; private set; }

    public static Result<MaterialWriteOff> Create(string number, Guid kitchenId, MaterialWriteOffReason reason)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (kitchenId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new MaterialWriteOff(number, kitchenId, reason);
    }

    public Result Confirm(Guid confirmedByEmployeeId)
    {
        if (confirmedByEmployeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        Status = DocumentStatus.Confirmed;
        ConfirmedByEmployeeId = confirmedByEmployeeId;

        return Result.Success();
    }

    /// <summary>KFIX-1/F12. The handler enforces the Draft-only guard externally, matching
    /// <see cref="Confirm"/>'s own guard style - this setter carries no invariant of its own.</summary>
    public void Cancel() => Status = DocumentStatus.Cancelled;

    public void MarkLinesChanged() => Touch();
}
