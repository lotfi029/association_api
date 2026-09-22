using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class UnitOfMeasureErrors
{
    public static readonly Error NotFound = Error.NotFound("UnitOfMeasure.NotFound", "Unit of measure was not found.");
}
