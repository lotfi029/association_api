namespace Kitchen.Domain.Distributions;

/// <summary>Plan §1. FEFO-by-use-by allocation result (K8's <c>MealBatchAllocator</c>) - one row
/// per (line, batch) draw, mirroring <c>Inventory.Domain.Distribution.DistributionItem</c>'s own
/// role but without a surrogate id, since a (LineId, MealBatchId) pair is naturally unique.</summary>
internal sealed class MealDistributionAllocation
{
    private MealDistributionAllocation()
    {
    }

    private MealDistributionAllocation(Guid lineId, Guid mealBatchId, int qty)
    {
        LineId = lineId;
        MealBatchId = mealBatchId;
        Qty = qty;
    }

    public Guid LineId { get; private set; }
    public Guid MealBatchId { get; private set; }
    public int Qty { get; private set; }

    public static MealDistributionAllocation Create(Guid lineId, Guid mealBatchId, int qty)
    {
        if (lineId == Guid.Empty)
        {
            throw new ArgumentException("Line id is required.", nameof(lineId));
        }

        if (mealBatchId == Guid.Empty)
        {
            throw new ArgumentException("Meal batch id is required.", nameof(mealBatchId));
        }

        if (qty <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(qty), "Quantity must be positive.");
        }

        return new MealDistributionAllocation(lineId, mealBatchId, qty);
    }
}
