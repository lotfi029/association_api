using SharedKernel;

namespace Kitchen.Domain.Errors;

/// <summary>FIX-5: the batch meal cost (<c>/meal-cost</c>, <c>/batch-money</c>). MC-A1's price-list and extras codes were
/// removed with those features.</summary>
internal static class CostingErrors
{
    public static readonly Error NoServings = Error.Conflict("Costing.NoServings", "The batch has no servings, so the cost of one meal cannot be computed.");
    public static readonly Error OrderCancelled = Error.Conflict("Costing.OrderCancelled", "The batch money of a cancelled production order cannot be edited.");
    public static readonly Error SeasonClosed = Error.Conflict("Costing.SeasonClosed", "The order's season is closed; its batch money can no longer be edited.");
}
