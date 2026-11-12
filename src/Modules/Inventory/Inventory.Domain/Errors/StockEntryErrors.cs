using SharedKernel;

namespace Inventory.Domain.Errors;

/// <summary>INV2: the unified movement document's errors. Codes ported from an old document keep that document's
/// meaning; the old codes (Receipt.*, Distribution.*, …) are retired in S6.</summary>
internal static class StockEntryErrors
{
    public static readonly Error NotFound = Error.NotFound("StockEntry.NotFound", "Stock entry was not found.");
    public static readonly Error ItemNotFound = Error.NotFound("StockEntry.ItemNotFound", "Stock entry line was not found.");
    public static readonly Error NotDraft = Error.Conflict("StockEntry.NotDraft", "This stock entry is not a draft; it can no longer be edited.");
    public static readonly Error NoItems = Error.Conflict("StockEntry.NoItems", "A stock entry needs at least one line before it can be submitted.");

    /// <summary>Plan §2.2: the purpose does not belong to the entry type.</summary>
    public static readonly Error PurposeMismatch = Error.BadRequest("StockEntry.PurposeMismatch", "This purpose does not belong to the entry type.");
    public static readonly Error AttachmentNotFound = Error.NotFound("StockEntry.AttachmentNotFound", "The attachment was not found.");
    public static readonly Error AttachmentContentMismatch = Error.BadRequest("StockEntry.AttachmentContentMismatch", "The file content does not match its extension.");
    public static readonly Error AttachmentNotAllowed = Error.Conflict("StockEntry.AttachmentNotAllowed", "A proof can be attached or removed only while the entry is a draft; nothing is attached to a cancelled entry.");
    public static readonly Error TypeChangeNotAllowed = Error.Conflict("StockEntry.TypeChangeNotAllowed", "The entry type cannot change on an edit; create a new entry instead.");
    public static readonly Error SourceWarehouseRequired = Error.BadRequest("StockEntry.SourceWarehouseRequired", "A source warehouse is required for this entry.");
    public static readonly Error TargetWarehouseRequired = Error.BadRequest("StockEntry.TargetWarehouseRequired", "A target warehouse is required for this entry.");
    public static readonly Error SourceWarehouseNotAllowed = Error.BadRequest("StockEntry.SourceWarehouseNotAllowed", "A receipt has no source warehouse.");
    public static readonly Error TargetWarehouseNotAllowed = Error.BadRequest("StockEntry.TargetWarehouseNotAllowed", "An issue has no target warehouse.");
    public static readonly Error SameWarehouse = Error.BadRequest("StockEntry.SameWarehouse", "The source and target warehouses must differ.");
    public static readonly Error SupplierRequired = Error.BadRequest("StockEntry.SupplierRequired", "A supplier is required for this purpose.");
    public static readonly Error FamilyRequired = Error.BadRequest("StockEntry.FamilyRequired", "A family is required for this purpose.");
    public static readonly Error KitchenRequired = Error.BadRequest("StockEntry.KitchenRequired", "A kitchen is required for this purpose.");
    public static readonly Error ReasonRequired = Error.BadRequest("StockEntry.ReasonRequired", "A reason is required for this purpose.");
    public static readonly Error DateInFuture = Error.BadRequest("StockEntry.DateInFuture", "The posting date cannot be in the future.");

    public static readonly Error NotSubmitted = Error.Conflict("StockEntry.NotSubmitted", "This stock entry is not submitted.");
    public static readonly Error NotReceivable = Error.Conflict("StockEntry.NotReceivable", "This stock entry is not waiting to be received.");
    public static readonly Error NotCancellable = Error.Conflict("StockEntry.NotCancellable", "This stock entry cannot be cancelled in its current status.");
    public static readonly Error AmendOnlyCancelled = Error.Conflict("StockEntry.AmendOnlyCancelled", "Only a cancelled stock entry can be amended.");
    public static readonly Error CancelReasonRequired = Error.BadRequest("StockEntry.CancelReasonRequired", "A reason is required to cancel.");
    public static readonly Error ShortfallReasonRequired = Error.BadRequest("StockEntry.ShortfallReasonRequired", "A reason is required when less is received than was sent.");
    public static readonly Error ReceivedQuantityInvalid = Error.BadRequest("StockEntry.ReceivedQuantityInvalid", "A received quantity must be between zero and the quantity sent.");

    // UOM: a line's unit (a balance is per (product, unit)).
    public static readonly Error UnitRequired = Error.BadRequest("StockEntry.UnitRequired", "Choose the unit of this line - the product has no default unit.");
    public static readonly Error UnitNotFound = Error.BadRequest("StockEntry.UnitNotFound", "The unit of measure was not found or is inactive.");
    public static readonly Error UnitMustBeDefault = Error.BadRequest(
        "StockEntry.UnitMustBeDefault", "A purchase-order receipt or a kitchen issue is in the product's default unit only.");
    public static readonly Error BatchUnitMismatch = Error.Conflict("StockEntry.BatchUnitMismatch", "The chosen batch is in another unit than this line.");

    // Ported gates (plan §2.4; the old document's rule named beside each).
    public static readonly Error SubmitNotPermitted = Error.Forbidden("StockEntry.SubmitNotPermitted", "You do not hold the permission to submit stock entries.");
    public static readonly Error InventoryPermissionRequired = Error.Forbidden("StockEntry.InventoryPermissionRequired", "This kind of stock entry needs the inventory permission itself.");
    public static readonly Error ProductNotFound = Error.BadRequest("StockEntry.ProductNotFound", "Product was not found.");
    public static readonly Error ProductInactive = Error.Conflict("StockEntry.ProductInactive", "One or more products on this entry are inactive.");
    public static readonly Error WarehouseInactive = Error.Conflict("StockEntry.WarehouseInactive", "This warehouse is inactive.");
    public static readonly Error QuantityMustBeInteger = Error.BadRequest("StockEntry.QuantityMustBeInteger", "This product's unit does not allow fractions.");
    public static readonly Error SupplierNotFound = Error.BadRequest("StockEntry.SupplierNotFound", "Supplier was not found.");
    public static readonly Error SupplierNotVendor = Error.BadRequest("StockEntry.SupplierNotVendor", "A purchase receipt needs a vendor supplier.");
    public static readonly Error SupplierIsVendor = Error.BadRequest("StockEntry.SupplierIsVendor", "A donation receipt needs a donor, not a vendor; use the purpose «شراء».");
    public static readonly Error ContributionKindMissing = Error.Conflict("StockEntry.ContributionKindMissing", "The goods contribution kind is missing or inactive.");
    public static readonly Error PurchaseOrderMismatch = Error.Conflict("StockEntry.PurchaseOrderMismatch", "The purchase order does not match this receipt's warehouse and supplier, or is not open.");
    public static readonly Error BatchNumberRequired = Error.BadRequest("StockEntry.BatchNumberRequired", "This batch-tracked product needs an expiry date (or a shelf life on the product).");
    public static readonly Error ReservedBatchNumber = Error.BadRequest("StockEntry.ReservedBatchNumber", "This batch number is reserved.");
    public static readonly Error SerialCountMismatch = Error.BadRequest("StockEntry.SerialCountMismatch", "The serial numbers must be one per unit, distinct and not blank.");
    public static readonly Error FamilyNotFound = Error.BadRequest("StockEntry.FamilyNotFound", "Family was not found.");
    public static readonly Error BeneficiaryNotInFamily = Error.BadRequest("StockEntry.BeneficiaryNotInFamily", "The person is not a member of this family.");
    public static readonly Error FamilyInactive = Error.Conflict("StockEntry.FamilyInactive", "This family is inactive.");
    public static readonly Error FamilyReturnToKitchenStore = Error.BadRequest("StockEntry.FamilyReturnToKitchenStore", "A family return is received into a main warehouse, never a kitchen store.");
    public static readonly Error WarehouseIsKitchenStore = Error.BadRequest("StockEntry.WarehouseIsKitchenStore", "Goods cannot be issued to a family from a kitchen store.");
    public static readonly Error KitchenNotFound = Error.BadRequest("StockEntry.KitchenNotFound", "Kitchen was not found.");
    public static readonly Error KitchenInactive = Error.Conflict("StockEntry.KitchenInactive", "This kitchen is inactive.");
    public static readonly Error WarehouseNotKitchenStore = Error.BadRequest("StockEntry.WarehouseNotKitchenStore", "A kitchen with its own store is issued from that store; otherwise from a main warehouse.");
    public static readonly Error RequestNotFound = Error.BadRequest("StockEntry.RequestNotFound", "Kitchen request was not found.");
    public static readonly Error RequestKitchenMismatch = Error.BadRequest("StockEntry.RequestKitchenMismatch", "The request belongs to another kitchen.");
    public static readonly Error RequestNotOpen = Error.Conflict("StockEntry.RequestNotOpen", "The kitchen request is not open.");
    public static readonly Error ProofRequired = Error.Conflict("StockEntry.ProofRequired", "Attach a proof of receipt before submitting.");
    public static readonly Error InsufficientStock = Error.Conflict("StockEntry.InsufficientStock", "Insufficient stock is available in this warehouse.");
    public static readonly Error InsufficientStockFromSource = Error.Conflict("StockEntry.InsufficientStockFromSource", "Not enough stock from the chosen source.");
    public static readonly Error BatchNotFound = Error.BadRequest("StockEntry.BatchNotFound", "Batch was not found for this product.");
    public static readonly Error BatchExpired = Error.Conflict("StockEntry.BatchExpired", "A chosen batch is expired.");
    public static readonly Error OverrideAllocationNotPermitted = Error.Forbidden("StockEntry.OverrideAllocationNotPermitted", "You do not hold the permission to choose a batch.");
    public static readonly Error OverrideBatchNotFromSource = Error.Conflict("StockEntry.OverrideBatchNotFromSource", "A chosen batch is not from the selected source.");
    public static readonly Error OverrideBatchNotInWarehouse = Error.Conflict("StockEntry.OverrideBatchNotInWarehouse", "A chosen batch is not held in this warehouse or is expired.");
    public static readonly Error OverrideBatchInsufficient = Error.Conflict("StockEntry.OverrideBatchInsufficient", "A chosen batch does not hold enough stock.");
    public static readonly Error SourceEntryInvalid = Error.Conflict("StockEntry.SourceEntryInvalid", "The linked issue must be a submitted issue to the same family from the same warehouse.");
    public static readonly Error ExceedsIssuedQuantity = Error.Conflict("StockEntry.ExceedsIssuedQuantity", "More is returned than was issued.");
    public static readonly Error AlreadyMovedOn = Error.Conflict("StockEntry.AlreadyMovedOn", "Some of these goods have already moved on; the entry can no longer be cancelled.");
    public static readonly Error HasReturns = Error.Conflict("StockEntry.HasReturns", "Goods were returned against this issue; it can no longer be cancelled.");
    public static readonly Error PurchaseOrderClosedShort = Error.Conflict("StockEntry.PurchaseOrderClosedShort", "The purchase order was closed short; its receipts can no longer be cancelled.");
    public static readonly Error StockSourceNotAllowed = Error.BadRequest("StockEntry.StockSourceNotAllowed", "A stock source applies to an issue to a family only.");
    public static readonly Error StockSourceSupplierMismatch = Error.BadRequest("StockEntry.StockSourceSupplierMismatch", "Choose the supplier exactly when the source is a supplier.");
    public static readonly Error LinkNotAllowed = Error.BadRequest("StockEntry.LinkNotAllowed", "This link does not belong to the entry's purpose.");

    /// <summary>RVF: a party (family, person, kitchen, supplier) the purpose does not use.</summary>
    /// <summary>RVF: a line for an item the linked purchase order does not have.</summary>
    public static readonly Error ProductNotOnPurchaseOrder = Error.BadRequest("StockEntry.ProductNotOnPurchaseOrder", "This item is not on the purchase order.");

    public static readonly Error PartyNotAllowed = Error.BadRequest("StockEntry.PartyNotAllowed", "This purpose does not take that party - remove it.");
    public static readonly Error ReceiveOnly = Error.Conflict("StockEntry.ReceiveOnly", "A kitchen return is received, not submitted or deleted.");
    public static readonly Error AlreadyAmended = Error.Conflict("StockEntry.AlreadyAmended", "This entry already has a live amendment.");
    public static readonly Error LinesRequired = Error.BadRequest("StockEntry.LinesRequired", "Add at least one line.");
}

/// <summary>INV2: the stock count's errors (ported from Adjustment.* where they meant the same).</summary>
internal static class StockCountErrors
{
    public static readonly Error NotFound = Error.NotFound("StockCount.NotFound", "Stock count was not found.");
    public static readonly Error ItemNotFound = Error.NotFound("StockCount.ItemNotFound", "Stock count line was not found.");
    public static readonly Error NotDraft = Error.Conflict("StockCount.NotDraft", "This stock count is not a draft; it can no longer be edited.");
    public static readonly Error NotSubmitted = Error.Conflict("StockCount.NotSubmitted", "This stock count is not submitted.");
    public static readonly Error NoItems = Error.Conflict("StockCount.NoItems", "A stock count needs at least one line before it can be submitted.");
    public static readonly Error OpeningReasonOnly = Error.BadRequest("StockCount.OpeningReasonOnly", "The reason «Opening» belongs to an opening count only.");
    public static readonly Error ReasonTextRequired = Error.BadRequest("StockCount.ReasonTextRequired", "A description is required for the reason «Other».");
    public static readonly Error ProductNotFound = Error.BadRequest("StockCount.ProductNotFound", "Product was not found.");
    public static readonly Error SupplierNotFound = Error.BadRequest("StockCount.SupplierNotFound", "The supplier was not found or is inactive.");
    public static readonly Error BatchNotFound = Error.BadRequest("StockCount.BatchNotFound", "Batch was not found for this product.");
    public static readonly Error BatchRequired = Error.BadRequest("StockCount.BatchRequired", "A batch-tracked product is counted per batch; choose its batch.");
    public static readonly Error BatchNotAllowedForUntrackedProduct = Error.BadRequest(
        "StockCount.BatchNotAllowedForUntrackedProduct", "This product is not batch-tracked; do not name a batch for its count line.");
    public static readonly Error QuantityMustBeInteger = Error.BadRequest("StockCount.QuantityMustBeInteger", "This product's unit does not allow fractional quantities.");
    public static readonly Error ExpiryRequired = Error.BadRequest("StockCount.ExpiryRequired", "A new batch of this product needs an expiry date (or a shelf life on the product).");
    public static readonly Error BatchNumberTaken = Error.Conflict("StockCount.BatchNumberTaken", "This product already has a batch with that number; count that batch instead.");
    public static readonly Error AlreadyMovedOn = Error.Conflict("StockCount.AlreadyMovedOn", "Some of what this count added has already moved on; it can no longer be cancelled.");
    public static readonly Error CannotSubmitOwnCount = Error.Forbidden(
        "StockCount.CannotSubmitOwnCount", "This count exceeds the approval threshold and requires a different user to submit it.");

    public static readonly Error UnitRequired = Error.BadRequest("StockCount.UnitRequired", "Choose the unit of this row - the product has no default unit.");
    public static readonly Error UnitNotFound = Error.BadRequest("StockCount.UnitNotFound", "The unit of measure was not found or is inactive.");

    /// <summary>UOM: a row is (product, batch, unit); Args[2] is the unit id (the template keeps its two slots).</summary>
    public static Error DuplicateLine(Guid productId, Guid? batchId, Guid? unitOfMeasureId = null) => Error.Conflict(
        "StockCount.DuplicateLine", "This count already has a line for product {0} (batch {1}).")
        with
    { Args = [productId.ToString(), batchId?.ToString() ?? "-", unitOfMeasureId?.ToString() ?? "-"] };

    /// <summary>UOM: Args[1] is the row's unit id.</summary>
    public static Error StockChangedSinceCount(Guid productId, Guid? unitOfMeasureId = null) => Error.Conflict(
        "StockCount.StockChangedSinceCount", "Stock for product {0} has changed since this line's count was taken - re-count and resubmit.")
        with
    { Args = [productId.ToString(), unitOfMeasureId?.ToString() ?? "-"] };
}
