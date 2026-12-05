using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Meals;

/// <summary>
/// KV2 (BRD MB-1…8, K2): one batch per confirmed run, <c>KMB_</c>. Expiry (<see cref="UseByUtc"/>) = production time + the
/// meal's shelf life. The sponsor is copied from the line (D2). Made = distributed + wasted + remaining (MB-8). Its status
/// (Available / Expired / Depleted) is derived.
/// </summary>
internal sealed class MealBatch : Entity
{
    private MealBatch()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid MealId { get; private set; }
    public Guid ProductionRunId { get; private set; }
    public Guid ProductionLineId { get; private set; }
    public Guid? SponsorSupplierId { get; private set; }
    public DateTime ProducedAtUtc { get; private set; }
    public DateTime UseByUtc { get; private set; }
    public int ProducedQty { get; private set; }
    public int RemainingQty { get; private set; }
    public decimal? UnitCost { get; private set; }

    /// <summary>Servings moved into an ordinary warehouse as stock (still the batch's, not distributed or wasted). Made =
    /// distributed + wasted + remaining + in warehouse.</summary>
    public int InWarehouseQty { get; private set; }

    public static Result<MealBatch> Create(
        string number, Guid mealId, Guid runId, Guid lineId, Guid? sponsorSupplierId,
        DateTime producedAtUtc, DateTime useByUtc, int producedQty, decimal? unitCost)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (mealId == Guid.Empty || runId == Guid.Empty || lineId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (producedQty <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new MealBatch
        {
            Number = number,
            MealId = mealId,
            ProductionRunId = runId,
            ProductionLineId = lineId,
            SponsorSupplierId = sponsorSupplierId,
            ProducedAtUtc = producedAtUtc,
            UseByUtc = useByUtc,
            ProducedQty = producedQty,
            RemainingQty = producedQty,
            UnitCost = unitCost is null ? null : decimal.Round(unitCost.Value, 4),
        };
    }

    public bool IsExpired(DateTime nowUtc) => UseByUtc <= nowUtc;

    public string StatusAt(DateTime nowUtc) => RemainingQty <= 0 ? "Depleted" : IsExpired(nowUtc) ? "Expired" : "Available";

    public void ReduceRemaining(int quantity) => RemainingQty -= quantity;

    public void Restore(int quantity) => RemainingQty += quantity;

    /// <summary>Servings leave the batch's remaining for a warehouse.</summary>
    public void MoveToWarehouse(int quantity)
    {
        RemainingQty -= quantity;
        InWarehouseQty += quantity;
    }

    /// <summary>Servings come back from a warehouse to the batch's remaining.</summary>
    public void ReturnFromWarehouse(int quantity)
    {
        InWarehouseQty -= quantity;
        RemainingQty += quantity;
    }
}
