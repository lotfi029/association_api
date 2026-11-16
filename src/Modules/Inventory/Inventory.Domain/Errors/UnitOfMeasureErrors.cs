using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class UnitOfMeasureErrors
{
    /// <summary>J (D-8): unit names are unique (trimmed, case and inner spaces folded).</summary>
    public static readonly Error NameTaken = Error.Conflict("UnitOfMeasure.NameTaken", "A unit with this name already exists.");

    public static readonly Error NotFound = Error.NotFound("UnitOfMeasure.NotFound", "Unit of measure was not found.");

    /// <summary>RV3 (INV-F2): fractions can't be turned off while stock of a product on this unit exists.</summary>
    public static readonly Error FractionsLocked = Error.Conflict(
        "UnitOfMeasure.FractionsLocked", "Stock already exists in this unit; fractions can no longer be turned off.");
}
