using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Planning;

/// <summary>Plan §1 + D-KIT-21 (owner amendment): requirements can be viewed in any status;
/// shortages-to-request and generate-orders both need <see cref="ProductionPlanStatus.Approved"/>;
/// <see cref="Close"/> is manual, gated on <c>Kitchen.Plans.Approve</c>. Only a Draft plan can be
/// edited.</summary>
internal sealed class ProductionPlan : Entity, IAuditable, ISeasonStamped
{
    private ProductionPlan()
    {
    }

    private ProductionPlan(string number, Guid kitchenId, DateOnly planDate)
    {
        Number = number;
        KitchenId = kitchenId;
        PlanDate = planDate;
        Status = ProductionPlanStatus.Draft;
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }

    /// <summary>SE-A1 (N3): the kitchen's Active season when this was created (stamped by
    /// <c>KitchenDbContext</c>); null only for rows the backfill could not place.</summary>
    public Guid? SeasonId { get; private set; }

    public void StampSeason(Guid seasonId) => SeasonId = seasonId;
    public DateOnly PlanDate { get; private set; }
    public ProductionPlanStatus Status { get; private set; }

    /// <summary>KS-A2 (P12): Manual (default) or QuickRequest.</summary>
    public PlanOrigin Origin { get; private set; } = PlanOrigin.Manual;

    /// <summary>KS-A2 (P13): the purchase order raised when this plan was released with something missing.</summary>
    public Guid? PurchaseOrderId { get; private set; }

    public void MarkQuickRequest() => Origin = PlanOrigin.QuickRequest;

    public void LinkPurchaseOrder(Guid purchaseOrderId) => PurchaseOrderId = purchaseOrderId;

    /// <summary>FIX-1 (A2): the plan's purchase order was cancelled.</summary>
    public void UnlinkPurchaseOrder() => PurchaseOrderId = null;

    public static Result<ProductionPlan> Create(string number, Guid kitchenId, DateOnly planDate)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (kitchenId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new ProductionPlan(number, kitchenId, planDate);
    }

    public void UpdateHeader(DateOnly planDate) => PlanDate = planDate;

    public void Approve() => Status = ProductionPlanStatus.Approved;

    public void Close() => Status = ProductionPlanStatus.Closed;

    public void MarkLinesChanged() => Touch();
}
