using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class WarehouseErrors
{
    public static readonly Error NotFound = Error.NotFound("Warehouse.NotFound", "Warehouse was not found.");

    public static readonly Error CodeTaken =
        Error.Conflict("Warehouse.CodeTaken", "This warehouse code is already in use.");

    public static readonly Error KeeperAlreadyAssigned =
        Error.Conflict("Warehouse.KeeperAlreadyAssigned", "This employee already keeps this warehouse.");

    public static readonly Error KeeperNotAssigned =
        Error.NotFound("Warehouse.KeeperNotAssigned", "This employee does not keep this warehouse.");
}
