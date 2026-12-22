using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class WarehouseErrors
{
    public static readonly Error NotFound = Error.NotFound("Warehouse.NotFound", "Warehouse was not found.");

    /// <summary>RVF: stock never moves into or out of an inactive warehouse (WarehouseActiveRule).</summary>
    /// <summary>RVF: deactivation refused while the warehouse holds stock, open documents, lendable units or lendings.</summary>
    public static readonly Error KitchenDefault = Error.Conflict(
        "Warehouse.KitchenDefault", "The warehouse is the default kitchen warehouse - choose another default in the kitchen warehouses list first.");

    public static readonly Error NeedsDefault = Error.Conflict(
        "Warehouse.NeedsDefault", "The warehouse is the default warehouse for needs - choose another default in the inventory settings first.");

    public static readonly Error HasOpenItems = Error.Conflict(
        "Warehouse.HasOpenItems", "The warehouse still holds stock, open documents, lendable units or lendings - move or close them first.");

    /// <summary>RVF: the keeper must be an existing, active employee.</summary>
    public static readonly Error KeeperEmployeeNotFound = Error.NotFound("Warehouse.KeeperEmployeeNotFound", "The employee was not found or is inactive.");

    public static readonly Error Inactive = Error.Conflict("Warehouse.Inactive", "The warehouse is inactive - no stock can move into or out of it.");

    /// <summary>KV2 (KC-5, SU-2): a kitchen store always requires receiving.</summary>
    public static readonly Error KitchenStoreRequiresReceiving = Error.Conflict(
        "Warehouse.KitchenStoreRequiresReceiving", "A kitchen store always requires receiving.");

    /// <summary>D12: a warehouse's category must exist, and be active unless the warehouse already has it.</summary>
    public static readonly Error CategoryInvalid = Error.BadRequest("Warehouse.CategoryInvalid", "The category was not found or is inactive.");

    /// <summary>D12: a category's name is unique after trimming.</summary>
    public static readonly Error CategoryNameTaken = Error.Conflict("WarehouseCategory.NameTaken", "Another warehouse category already has this name.");

    public static readonly Error CategoryNotFound = Error.NotFound("WarehouseCategory.NotFound", "The warehouse category was not found.");

    /// <summary>D12: the seeded «عام» category is the default and stays active.</summary>
    public static readonly Error CategoryGeneralLocked = Error.Conflict("WarehouseCategory.GeneralLocked", "The general category can't be deactivated.");

    /// <summary>KPW: a warehouse's fund must exist and be active.</summary>
    public static readonly Error FundInvalid = Error.BadRequest("Warehouse.FundInvalid", "The fund was not found or is inactive.");

    /// <summary>KS-A1 (S7): a write on a kitchen store from the module the setting does not allow.
    /// The one argument is the managing module's resource key (<c>Module.Kitchen</c> /
    /// <c>Module.Inventory</c>), so the Arabic message names it.</summary>
    /// <summary>RV3 (INV-F3): a kitchen-store permission stands in for the inventory one only on the
    /// kitchen side of a kitchen store - on a main warehouse the inventory permission itself is needed.</summary>
    public static readonly Error InventoryPermissionRequired = Error.Forbidden(
        "Warehouse.InventoryPermissionRequired", "This action on this warehouse needs the inventory permission, not the kitchen-store one.");

    public static readonly Error CodeTaken =
        Error.Conflict("Warehouse.CodeTaken", "This warehouse code is already in use.");

    public static readonly Error KeeperAlreadyAssigned =
        Error.Conflict("Warehouse.KeeperAlreadyAssigned", "This employee already keeps this warehouse.");

    public static readonly Error KeeperNotAssigned =
        Error.NotFound("Warehouse.KeeperNotAssigned", "This employee does not keep this warehouse.");
}
