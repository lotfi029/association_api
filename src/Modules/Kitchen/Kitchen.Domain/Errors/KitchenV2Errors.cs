using SharedKernel;

namespace Kitchen.Domain.Errors;

/// <summary>KV2: the error codes of the rebuilt kitchen (fixed text → ar + en resx; parameterized → Args).</summary>
internal static class LineErrors
{
    public static readonly Error NotFound = Error.NotFound("Line.NotFound", "Production line not found.");
    public static readonly Error OtherCostNotFound = Error.NotFound("Line.OtherCostNotFound", "Other cost not found on this production line.");
    public static readonly Error OtherCostLineCancelled = Error.Conflict("Line.OtherCostLineCancelled", "The production line is cancelled - it takes no other costs.");
    public static readonly Error OtherCostPaymentRecording = Error.Conflict("Line.OtherCostPaymentRecording", "The cost's expense is still being recorded in the line's fund - try again in a moment.");
    public static readonly Error OtherCostPaymentPending = Error.Conflict("Line.OtherCostPaymentPending", "The cost's expense is waiting for approval - it can only be removed.");
    public static readonly Error OtherCostPaid = Error.Conflict("Line.OtherCostPaid", "The cost was paid from the line's fund - it can't be changed or removed.");
    public static readonly Error OtherCostNoFund = Error.Conflict("Line.OtherCostNoFund", "Choose the production line's fund before adding a cost.");
    public static readonly Error NotDraft = Error.Conflict("Line.NotDraft", "Only a draft production line can be changed this way.");
    public static readonly Error NotOpen = Error.Conflict("Line.NotOpen", "The production line is closed or cancelled.");
    public static readonly Error QuantityLocked = Error.Conflict("Line.QuantityLocked", "The planned servings are locked after the first confirmed run.");
    public static readonly Error ServingsRequired = Error.BadRequest("Line.ServingsRequired", "Servings must be a whole number above zero.");
    public static readonly Error NoRecipe = Error.Conflict("Line.NoRecipe", "The meal has no active recipe version.");
    public static readonly Error MealInactive = Error.Conflict("Line.MealInactive", "An inactive meal can't be requested.");
    public static readonly Error PlanMismatch = Error.Conflict("Line.PlanMismatch", "The operational plan belongs to another meal or season, or is not open.");
    public static readonly Error HasRuns = Error.Conflict("Line.HasRuns", "The line already has confirmed runs.");
    public static readonly Error CloseReasonRequired = Error.BadRequest("Line.CloseReasonRequired", "A reason is required to close a line short.");
    public static readonly Error NotApproved = Error.Conflict("Line.NotApproved", "Approve the production line first.");
    public static readonly Error NotReady = Error.Conflict("Line.NotReady", "Only a line ready for production can start production.");
    public static readonly Error NotInProduction = Error.Conflict("Line.NotInProduction", "Press «إنتاج» before finishing production.");
    public static readonly Error InProduction = Error.Conflict("Line.InProduction", "A line in production can't be cancelled.");
    public static readonly Error NothingReady = Error.Conflict("Line.NothingReady", "No line of this request is ready for production.");
    public static readonly Error NotProduced = Error.Conflict("Line.NotProduced", "Leftover is returned after «تم الإنتاج».");
    public static readonly Error SourcesRequired = Error.Conflict("Line.SourcesRequired", "Choose the line's fund and warehouse before approving it.");
    public static readonly Error FundInvalid = Error.Conflict("Line.FundInvalid", "The chosen fund doesn't exist or is inactive.");
    public static readonly Error WarehouseInvalid = Error.Conflict("Line.WarehouseInvalid", "The chosen warehouse doesn't exist or is inactive.");
    public static readonly Error WarehouseLocked = Error.Conflict("Line.WarehouseLocked", "The warehouse is fixed once the line is approved.");
    public static readonly Error SourcesLocked = Error.Conflict("Line.SourcesLocked", "The fund and the warehouse are fixed once production starts.");
    public static readonly Error ReturnExceedsLeft = Error.Conflict("Line.ReturnExceedsLeft", "You can return at most {1} of {0}.");
}

internal static class RunErrors
{
    public static readonly Error NotFound = Error.NotFound("Run.NotFound", "Production run not found.");
    public static readonly Error ServingsRequired = Error.BadRequest("Run.ServingsRequired", "Servings must be a whole number above zero.");
    public static readonly Error TimesInvalid = Error.BadRequest("Run.TimesInvalid", "The run's end time must be after its start time.");
    public static readonly Error LineNotProducible = Error.Conflict("Run.LineNotProducible", "The line is not ready to produce.");
    public static readonly Error VarianceReasonRequired = Error.BadRequest("Run.VarianceReasonRequired", "An ingredient differs from the plan above the threshold - a reason is required.");
    public static readonly Error ExceedsAvailable = Error.Conflict("Run.ExceedsAvailable", "Not enough of {0} in the kitchen store: needed {1}, available {2}.");
    public static readonly Error ExceedsMaxProducible = Error.Conflict("Run.ExceedsMaxProducible", "At most {0} servings can be produced from what is available.");
}

internal static class RecipeErrors
{
    public static readonly Error NotFound = Error.NotFound("Recipe.NotFound", "Recipe version not found.");
    public static readonly Error Frozen = Error.Conflict("Recipe.Frozen", "This recipe version is used by production and is frozen - create a new version.");
    public static readonly Error YieldRequired = Error.BadRequest("Recipe.YieldRequired", "A per-batch recipe needs a batch size above zero.");
    public static readonly Error NoIngredients = Error.Conflict("Recipe.NoIngredients", "The recipe version has no ingredients.");
    public static readonly Error QuantityRequired = Error.BadRequest("Recipe.QuantityRequired", "The ingredient quantity must be above zero.");
    public static readonly Error DuplicateIngredient = Error.Conflict("Recipe.DuplicateIngredient", "The item is already an ingredient of this version.");
}

internal static class ProductionRequestErrors
{
    public static readonly Error NotFound = Error.NotFound("ProductionRequest.NotFound", "Production request not found.");
    public static readonly Error SeasonRequired = Error.Conflict("ProductionRequest.SeasonRequired", "The kitchen has no active season - choose a season.");
    public static readonly Error SeasonNotActive = Error.Conflict("ProductionRequest.SeasonNotActive", "The season is not active in this kitchen.");
    public static readonly Error NoLines = Error.Conflict("ProductionRequest.NoLines", "The request has no lines.");
    public static readonly Error PeriodInvalid = Error.BadRequest("ProductionRequest.PeriodInvalid", "The production period's end must be on or after its start.");
    public static readonly Error Closed = Error.Conflict("ProductionRequest.Closed", "The request is closed - its cost sheet is frozen.");
    public static readonly Error PriceNotFound = Error.NotFound("ProductionRequest.PriceNotFound", "The request has no price of its own for this item.");
    public static readonly Error PriceItemNotOnRequest = Error.BadRequest("ProductionRequest.PriceItemNotOnRequest", "The item is not a material of this request.");
    public static readonly Error OtherCostNotFound = Error.NotFound("ProductionRequest.OtherCostNotFound", "Other cost not found on this request.");
    public static readonly Error OtherCostLineInvalid = Error.BadRequest("ProductionRequest.OtherCostLineInvalid", "The line is not a live line of this request.");
    public static readonly Error OtherCostRequestCancelled = Error.Conflict("ProductionRequest.OtherCostRequestCancelled", "The request is cancelled - it takes no other costs.");
    public static readonly Error OtherCostPaymentRecording = Error.Conflict("ProductionRequest.OtherCostPaymentRecording", "The cost's expense is still being recorded in the Kitchen fund - try again in a moment.");
    public static readonly Error OtherCostPaymentPending = Error.Conflict("ProductionRequest.OtherCostPaymentPending", "The cost's expense is waiting for approval - it can only be removed.");
    public static readonly Error OtherCostPaid = Error.Conflict("ProductionRequest.OtherCostPaid", "The cost was paid from the Kitchen fund - it can't be changed or removed.");
}

internal static class SupplyErrors
{
    public static readonly Error SourceRequired = Error.BadRequest("Supply.SourceRequired", "Choose the warehouse to request from.");
    public static readonly Error SourceIsStore = Error.Conflict("Supply.SourceIsStore", "Request from another warehouse, not the line's own.");
    public static readonly Error NothingToRequest = Error.Conflict("Supply.NothingToRequest", "Nothing is missing for this line.");
    public static readonly Error StoreMissing = Error.Conflict("KitchenStock.StoreMissing", "No default kitchen warehouse is set; choose one in the kitchen warehouses list.");
    public static readonly Error DefaultInactive = Error.Conflict(
        "KitchenStore.DefaultInactive", "The default kitchen warehouse is inactive; choose an active default in the kitchen warehouses list.");
    public static readonly Error TransferNotFound = Error.NotFound("Supply.TransferNotFound", "Kitchen transfer not found.");
    public static readonly Error PurchaseOrderNotFound = Error.NotFound("Supply.PurchaseOrderNotFound", "Purchase order not found, or it is not for one of your kitchens.");
    public static readonly Error NothingToBuy = Error.Conflict("Supply.NothingToBuy", "Nothing is left to buy for the chosen lines.");
    public static readonly Error PurchaseOrderNotDraft = Error.Conflict(
        "Supply.PurchaseOrderNotDraft", "Lines can be added only to a draft purchase order into this kitchen's store.");
    public static readonly Error SupplierInvalid = Error.Conflict("Supply.SupplierInvalid", "Choose an active supplier.");
    public static readonly Error LineNotPurchasable = Error.Conflict("Supply.LineNotPurchasable", "Only an approved line waiting for materials can be bought for.");
    public static readonly Error PurchaseWarehouseMismatch = Error.Conflict(
        "Supply.PurchaseWarehouseMismatch", "A purchase order goes to the lines' own warehouse; pick lines of one warehouse.");
    public static readonly Error PurchaseItemInvalid = Error.BadRequest(
        "Supply.PurchaseItemInvalid", "An item on the purchase order is missing or inactive, its unit can't be converted, or its quantity is not above zero.");
    public static readonly Error PurchaseItemNotWhole = Error.BadRequest(
        "Supply.PurchaseItemNotWhole", "An item's stock unit takes no fractions - the quantity in that unit must be a whole number.");
    public static readonly Error PurchaseItemPriceConflict = Error.BadRequest(
        "Supply.PurchaseItemPriceConflict", "The same item is listed twice with different prices.");
    public static readonly Error PurchaseItemLineInvalid = Error.BadRequest("Supply.PurchaseItemLineInvalid", "An item names a production line that isn't one of the chosen lines.");
    public static readonly Error PurchaseFileTooLarge = Error.BadRequest("Supply.PurchaseFileTooLarge", "The receipt file is larger than 10 MB.");
}

internal static class KitchenReturnErrors
{
    public static readonly Error ExceedsLineBalance = Error.Conflict("Return.ExceedsLineBalance", "More than the line retains of {0}: retained {1}.");
    public static readonly Error ExceedsShared = Error.Conflict("Return.ExceedsShared", "More than the kitchen store's shared stock of {0}: {1}.");
}


internal static class DeleteErrors
{
    public static readonly Error PlanChanged = Error.Conflict("Delete.PlanChanged", "What this delete takes with it has changed since the preview - review the new preview.");
    public static readonly Error StockUsedElsewhere = Error.Conflict("Delete.StockUsedElsewhere", "The materials were already consumed by line {0} - delete or reverse its run first.");
    /// <summary>D11: no cascade - records still depend on the row ({0} = the row, {1} = the blockers, {2} = the delete order).</summary>
    public static readonly Error HasDependents = Error.Conflict("Delete.HasDependents", "Can't delete {0}: {1} depend on it. Delete first: {2}.");
    public static readonly Error ReasonRequired = Error.BadRequest("Delete.ReasonRequired", "A reason is required to delete.");
    public static readonly Error OutsideScope = Error.Forbidden(
        "Delete.OutsideScope", "This delete would also remove records of a kitchen you don't manage - it needs a user who manages every kitchen involved.");
    /// <summary>FIX-K5: an execute with no token - the preview's token is required (BRD §19.1 hardened).</summary>
    public static readonly Error TokenRequired = Error.Conflict("Delete.TokenRequired", "Review the delete preview first - its token is required to delete.");
}

internal static class MasterErrors
{
    public static readonly Error NameTaken = Error.Conflict("Master.NameTaken", "The name is already used.");
    public static readonly Error CategoryNotFound = Error.NotFound("MealCategory.NotFound", "Meal category not found.");
    public static readonly Error CategoryInactive = Error.Conflict("MealCategory.Inactive", "The meal category is inactive.");
    public static readonly Error ItemNotFound = Error.NotFound("Recipe.ItemNotFound", "The item was not found in Inventory.");
    public static readonly Error ItemInactive = Error.Conflict("Recipe.ItemInactive", "The item is inactive.");
    public static readonly Error UnitNotConvertible = Error.Conflict("Recipe.UnitNotConvertible", "The unit doesn't convert to the item's stock unit.");
    public static readonly Error IngredientNotFound = Error.NotFound("Recipe.IngredientNotFound", "Recipe ingredient not found.");
}

internal static class ReportErrors
{
    /// <summary>Same code as Suppliers' own (one resx entry, the Report.ExportNotPermitted precedent).</summary>
    public static readonly Error SupplierNotFound = Error.NotFound("Supplier.NotFound", "Supplier was not found.");
}

/// <summary>FIX-K4: the kitchen row reports' CSV export - the code strings Inventory and Finance already use (one resx entry each).</summary>
internal static class KitchenReportErrors
{
    public static readonly Error ExportNotPermitted = Error.Forbidden("Report.ExportNotPermitted", "You do not hold permission to export this report.");
    public static readonly Error FormatInvalid = Error.BadRequest("Report.FormatInvalid", "The format must be json or csv.");
}

/// <summary>KL-A6: «مخازن المطبخ».</summary>
internal static class KitchenWarehouseErrors
{
    public static readonly Error NotFound = Error.NotFound("KitchenWarehouse.NotFound", "The warehouse is not on the kitchen's warehouse list.");
    public static readonly Error WarehouseInvalid = Error.Conflict("KitchenWarehouse.WarehouseInvalid", "The warehouse doesn't exist or is inactive.");
    public static readonly Error AlreadyListed = Error.Conflict("KitchenWarehouse.AlreadyListed", "The warehouse is already on the kitchen's warehouse list.");
    public static readonly Error InUse = Error.Conflict("KitchenWarehouse.InUse", "Open production lines use this warehouse: {0}. Close or move them first.");
    public static readonly Error NotOnList = Error.Conflict("KitchenWarehouse.NotOnList", "Choose one of the kitchen's warehouses («مخازن المطبخ»).");
}
