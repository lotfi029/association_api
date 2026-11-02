using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Requests;

/// <summary>Plan §1. Status is computed from lines by the K4 handler, not stored logic here -
/// <see cref="SetStatus"/> is the entity's own narrow setter, called by the handler after it
/// recomputes. D-KIT-20 (owner amendment): <see cref="MaterialRequestStatus.Closed"/> is reachable
/// only from <see cref="MaterialRequestStatus.PartiallyIssued"/>, via <see cref="Close"/>.</summary>
internal sealed class MaterialRequest : Entity, IAuditable, ISeasonStamped
{
    private MaterialRequest()
    {
    }

    private MaterialRequest(
        string number, Guid kitchenId, DateOnly neededBy, Guid? sourcePlanId, MaterialRequestPurpose purpose, Guid? sourcePurchaseOrderId)
    {
        Number = number;
        KitchenId = kitchenId;
        NeededBy = neededBy;
        Status = MaterialRequestStatus.Draft;
        SourcePlanId = sourcePlanId;
        Purpose = purpose;
        SourcePurchaseOrderId = sourcePurchaseOrderId;
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }

    /// <summary>SE-A1 (N3): the kitchen's Active season when this was created (stamped by
    /// <c>KitchenDbContext</c>); null only for rows the backfill could not place.</summary>
    public Guid? SeasonId { get; private set; }

    public void StampSeason(Guid seasonId) => SeasonId = seasonId;
    public DateOnly NeededBy { get; private set; }
    public MaterialRequestStatus Status { get; private set; }
    public string? RejectReason { get; private set; }
    public Guid? SourcePlanId { get; private set; }

    /// <summary>SE-A2 (F1): Manual for a hand-built request; a plan's requests say why they exist. At most
    /// one live request per (plan, purpose, source PO) - the unique index.</summary>
    public MaterialRequestPurpose Purpose { get; private set; } = MaterialRequestPurpose.Manual;

    /// <summary>SE-A2 (F1): the purchase order a TopUp request delivers (bare Guid into inv).</summary>
    public Guid? SourcePurchaseOrderId { get; private set; }

    /// <summary>KX (C3, X-D18): the extra whose store part this request carries (purpose Extra). Unique among live
    /// requests per (extra, source PO) - the approval-time request has no PO, a received purchase's has its PO.</summary>
    public Guid? SourceExtraId { get; private set; }

    public static Result<MaterialRequest> CreateForExtra(
        string number, Guid kitchenId, DateOnly neededBy, Guid? planId, Guid extraId, Guid? sourcePurchaseOrderId)
    {
        Result<MaterialRequest> created = Create(number, kitchenId, neededBy, planId, MaterialRequestPurpose.Extra, sourcePurchaseOrderId);
        if (created.IsFailure)
        {
            return created;
        }

        MaterialRequest request = created.Value!;
        request.SourceExtraId = extraId;
        return request;
    }

    public static Result<MaterialRequest> Create(
        string number, Guid kitchenId, DateOnly neededBy, Guid? sourcePlanId,
        MaterialRequestPurpose purpose = MaterialRequestPurpose.Manual, Guid? sourcePurchaseOrderId = null)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (kitchenId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new MaterialRequest(number, kitchenId, neededBy, sourcePlanId, purpose, sourcePurchaseOrderId);
    }

    public void UpdateHeader(DateOnly neededBy) => NeededBy = neededBy;

    public void Submit() => Status = MaterialRequestStatus.Submitted;

    /// <summary>Called by the K4 handler after it recomputes <see cref="MaterialRequestLine.IssuedQty"/>
    /// totals - a business-state fact derived from the lines, never asserted directly by a
    /// caller.</summary>
    public void SetStatus(MaterialRequestStatus status) => Status = status;

    public Result Reject(string reason)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        Status = MaterialRequestStatus.Rejected;
        RejectReason = reason;

        return Result.Success();
    }

    public void Cancel() => Status = MaterialRequestStatus.Cancelled;

    /// <summary>D-KIT-20: only from <see cref="MaterialRequestStatus.PartiallyIssued"/> - the
    /// handler checks the current status before calling this.</summary>
    public void Close() => Status = MaterialRequestStatus.Closed;

    public void MarkLinesChanged() => Touch();
}
