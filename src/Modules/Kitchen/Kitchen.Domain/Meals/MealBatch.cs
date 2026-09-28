using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Meals;

/// <summary>Plan §1, amended by D-KIT-15 (owner). <see cref="ProducedQty"/> is full batches
/// (<c>ceil(Servings/Yield) * Yield</c>, D-KIT-14's own ceil rule applied to the produced side too)
/// - everything actually cooked is tracked and costed, not just the ordered
/// <c>ProductionOrder.Servings</c>. <see cref="UnitCost"/> = <c>TotalCost / ProducedQty</c>
/// (supersedes the plan's own <c>/ Servings</c>). <see cref="ProductionOrderId"/> is unique - one
/// batch per order.</summary>
internal sealed class MealBatch : Entity, ISeasonStamped
{
    private MealBatch()
    {
    }

    private MealBatch(
        Guid kitchenId, Guid mealId, Guid productionOrderId, DateTime producedAtUtc, DateTime useByUtc,
        decimal producedQty, decimal? unitCost, bool isPartiallyValued)
    {
        KitchenId = kitchenId;
        MealId = mealId;
        ProductionOrderId = productionOrderId;
        ProducedAtUtc = producedAtUtc;
        UseByUtc = useByUtc;
        ProducedQty = producedQty;
        RemainingQty = producedQty;
        UnitCost = unitCost;
        IsPartiallyValued = isPartiallyValued;
    }

    public Guid KitchenId { get; private set; }

    /// <summary>SE-A1 (N3): the kitchen's Active season when this was created (stamped by
    /// <c>KitchenDbContext</c>); null only for rows the backfill could not place.</summary>
    public Guid? SeasonId { get; private set; }

    public void StampSeason(Guid seasonId) => SeasonId = seasonId;
    public Guid MealId { get; private set; }
    public Guid ProductionOrderId { get; private set; }
    public DateTime ProducedAtUtc { get; private set; }
    public DateTime UseByUtc { get; private set; }
    public decimal ProducedQty { get; private set; }
    public decimal RemainingQty { get; private set; }
    public decimal? UnitCost { get; private set; }
    public bool IsPartiallyValued { get; private set; }

    /// <summary>KS-A2 (P2): copied from the production order at produce.</summary>
    public Guid? SponsorSupplierId { get; private set; }

    public void CopySponsor(Guid? sponsorSupplierId) => SponsorSupplierId = sponsorSupplierId;

    public static MealBatch Create(
        Guid kitchenId, Guid mealId, Guid productionOrderId, DateTime producedAtUtc, DateTime useByUtc,
        decimal producedQty, decimal? unitCost, bool isPartiallyValued)
    {
        if (kitchenId == Guid.Empty)
        {
            throw new ArgumentException("Kitchen id is required.", nameof(kitchenId));
        }

        if (mealId == Guid.Empty)
        {
            throw new ArgumentException("Meal id is required.", nameof(mealId));
        }

        if (productionOrderId == Guid.Empty)
        {
            throw new ArgumentException("Production order id is required.", nameof(productionOrderId));
        }

        if (producedQty <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(producedQty), "Produced quantity must be positive.");
        }

        return new MealBatch(kitchenId, mealId, productionOrderId, producedAtUtc, useByUtc, producedQty, unitCost, isPartiallyValued);
    }

    /// <summary>Conditional decrement happens at the SQL layer
    /// (<c>MealStockEngine.TryDecrementAsync</c>) - this setter exists for the read-model /
    /// in-memory reconciliation after a successful conditional decrement, not as the guard
    /// itself.</summary>
    public void ReduceRemaining(decimal quantity) => RemainingQty -= quantity;
}
