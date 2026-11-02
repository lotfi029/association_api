using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Production;

/// <summary>Plan §1. <see cref="PlannedQty"/> comes from the recipe at Draft-create time
/// (D-KIT-14's ceil rule); <see cref="ActualQty"/> is editable while the order is Draft and is
/// what Produce (K7) actually allocates against.</summary>
internal sealed class ProductionOrderLine : Entity
{
    private ProductionOrderLine()
    {
    }

    private ProductionOrderLine(Guid orderId, Guid productId, decimal plannedQty, decimal actualQty)
    {
        OrderId = orderId;
        ProductId = productId;
        PlannedQty = plannedQty;
        ActualQty = actualQty;
    }

    public Guid OrderId { get; private set; }
    public Guid ProductId { get; private set; }
    public decimal PlannedQty { get; private set; }
    public decimal ActualQty { get; private set; }

    /// <summary>KX (FR-017.9): a line created by an approved extra, not from the recipe. Left out of the plan
    /// shortfall, top-up and plan re-request (X-D15); kept in readiness coverage, Produce and costing.</summary>
    public bool IsExtra { get; private set; }

    /// <summary>KX: the <see cref="ProductionExtra"/> that created this line; null on a recipe line.</summary>
    public Guid? ExtraId { get; private set; }

    /// <summary>KX (X-D19): consumed, but kept out of the meal cost (the extra is charged to kitchen overhead).</summary>
    public bool ChargeToOverhead { get; private set; }

    public static Result<ProductionOrderLine> Create(Guid orderId, Guid productId, decimal plannedQty)
    {
        if (orderId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (productId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (plannedQty <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new ProductionOrderLine(orderId, productId, plannedQty, plannedQty);
    }

    /// <summary>KX (§3.4): the order line of an approved extra - planned = actual = the extra's quantity.</summary>
    public static Result<ProductionOrderLine> CreateExtra(Guid orderId, Guid productId, decimal quantity, Guid extraId, bool chargeToOverhead)
    {
        Result<ProductionOrderLine> created = Create(orderId, productId, quantity);
        if (created.IsFailure)
        {
            return created;
        }

        ProductionOrderLine line = created.Value!;
        line.IsExtra = true;
        line.ExtraId = extraId;
        line.ChargeToOverhead = chargeToOverhead;
        return line;
    }

    /// <summary>KX (R3/R2): an extra line shrinks - planned to <paramref name="plannedQty"/>, actual never above it.
    /// The caller deletes the line instead when nothing would be left (C9: a 0 line would fail Produce).</summary>
    public Result ReduceExtra(decimal plannedQty)
    {
        if (!IsExtra)
        {
            return DomainErrors.ValueInvalid;
        }

        if (plannedQty <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        PlannedQty = plannedQty;
        ActualQty = Math.Min(ActualQty, plannedQty);

        return Result.Success();
    }

    /// <summary>Draft-only - the caller checks the order's own status before calling.</summary>
    public Result UpdateActualQuantity(decimal actualQty)
    {
        if (actualQty <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        ActualQty = actualQty;

        return Result.Success();
    }
}
