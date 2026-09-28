using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class CostingErrors
{
    /// <summary>MC (§7): a price or amount below zero.</summary>
    public static readonly Error PriceInvalid = Error.BadRequest("Costing.PriceInvalid", "A price or amount cannot be negative.");

    public static readonly Error PriceNotFound = Error.NotFound("Costing.PriceNotFound", "The price row was not found.");

    /// <summary>FIX-2 (B7): one active price per product, kitchen and effective date.</summary>
    public static readonly Error PriceDuplicate = Error.Conflict(
        "Costing.PriceDuplicate", "An active price already exists for this product from this date; deactivate it first.");

    /// <summary>FIX-2 (B7): a price row's amount and date never change - add a new row instead.</summary>
    public static readonly Error PriceImmutable = Error.BadRequest(
        "Costing.PriceImmutable", "A price's amount and date cannot be changed; add a new price row instead.");

    public static readonly Error ExtraNotFound = Error.NotFound("Costing.ExtraNotFound", "The cost extra was not found.");

    /// <summary>MC-A1 (M4): order extras are editable while the order is open or up to 7 days after produce.</summary>
    public static readonly Error ExtrasLocked = Error.Conflict(
        "Costing.ExtrasLocked", "The order's extras can only be changed while it is open or up to 7 days after production.");
}
