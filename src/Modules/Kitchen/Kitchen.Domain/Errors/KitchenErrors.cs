using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class KitchenErrors
{
    public static readonly Error NotFound = Error.NotFound("Kitchen.NotFound", "Kitchen was not found.");

    public static readonly Error StaffAlreadyAssigned =
        Error.Conflict("Kitchen.StaffAlreadyAssigned", "This employee is already staff of this kitchen.");

    public static readonly Error StaffNotAssigned =
        Error.NotFound("Kitchen.StaffNotAssigned", "This employee is not staff of this kitchen.");

    /// <summary>SE-A1 (N9): close the season instead of deactivating the kitchen.</summary>
    public static readonly Error HasActiveSeason = Error.Conflict(
        "Kitchen.HasActiveSeason", "The kitchen has an active season; close the season instead.");

    /// <summary>FIX-1 (A8, SE N8): a closed season deactivated the kitchen - user writes are refused.</summary>
    public static readonly Error Inactive = Error.Conflict(
        "Kitchen.Inactive", "The kitchen is inactive — activate a new season first.");

    /// <summary>RV4 (KIT-M1/M2): the move would eat into stock a Ready order has reserved (SE-A2 R1 / FIX-1 A4).
    /// Rejected, never demoted (S1): the Ready order keeps its materials.</summary>
    public static readonly Error StockReserved = Error.Conflict(
        "KitchenStock.Reserved", "This would use stock reserved for an order that is ready to produce.");
}
