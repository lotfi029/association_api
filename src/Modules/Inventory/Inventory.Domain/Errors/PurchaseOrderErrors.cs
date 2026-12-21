using SharedKernel;

namespace Inventory.Domain.Errors;

/// <summary>KS-A2 (P8/P9/P15).</summary>
internal static class PurchaseOrderErrors
{
    /// <summary>RV3 (INV-F5): FR-UOM-002.</summary>
    public static readonly Error QuantityMustBeInteger = Error.BadRequest("PurchaseOrder.QuantityMustBeInteger", "This product's unit does not allow fractional quantities.");

    public static readonly Error NotFound = Error.NotFound("PurchaseOrder.NotFound", "Purchase order was not found.");
    public static readonly Error LineNotFound = Error.NotFound("PurchaseOrder.LineNotFound", "Purchase order line was not found.");
    public static readonly Error NotEditable = Error.Conflict("PurchaseOrder.NotEditable", "This purchase order can no longer be changed.");
    public static readonly Error SupplierRequired = Error.BadRequest("PurchaseOrder.SupplierRequired", "Choose a supplier before sending the purchase order.");
    public static readonly Error HasReceipts = Error.Conflict("PurchaseOrder.HasReceipts", "A purchase order with receipts cannot be cancelled.");
    public static readonly Error NoLines = Error.Conflict("PurchaseOrder.NoLines", "A purchase order needs at least one line before it is sent.");
    public static readonly Error DuplicateProduct = Error.Conflict("PurchaseOrder.DuplicateProduct", "This product is already on the purchase order.");
    public static readonly Error ProductNotFound = Error.BadRequest("PurchaseOrder.ProductNotFound", "Product was not found.");
    public static readonly Error SupplierNotFound = Error.BadRequest("PurchaseOrder.SupplierNotFound", "Supplier was not found or is inactive.");

    /// <summary>PNK D13: the supplier's type is not allowed by the purchase-order rule (Args = the rule's Arabic name).</summary>
    public static Error SupplierTypeNotAllowed(string featureNameAr) =>
        Error.Conflict("Supplier.TypeNotAllowed", "This party's type is not allowed for {0}.") with { Args = [featureNameAr] };

    // FIX-1
    public static readonly Error NotPartiallyReceived = Error.Conflict("PurchaseOrder.NotPartiallyReceived", "Only a partially received purchase order can be closed short.");
    public static readonly Error HasDraftReceipts = Error.Conflict("PurchaseOrder.HasDraftReceipts", "A draft receipt is linked to this purchase order; submit or delete it first.");
    public static readonly Error ClosedShortLocked = Error.Conflict("PurchaseOrder.ClosedShortLocked", "The purchase order was closed short; its receipts can no longer be cancelled.");
    public static readonly Error KitchenRaisedWarehouseLocked = Error.Conflict("PurchaseOrder.KitchenRaisedWarehouseLocked", "A purchase order raised by the kitchen cannot move to another warehouse.");

    // KD-3: the two-step kitchen purchase order.
    public static readonly Error NotKitchenRaised = Error.Conflict("PurchaseOrder.NotKitchenRaised", "Only a purchase order raised by the kitchen takes the kitchen approval.");
    public static readonly Error VendorRequired = Error.Conflict("PurchaseOrder.VendorRequired", "Choose an active vendor before the kitchen approval.");
    public static readonly Error KitchenApprovalRequired = Error.Conflict("PurchaseOrder.KitchenApprovalRequired", "The kitchen manager must approve this purchase order before the finance approval.");
    public static readonly Error FinanceApprovalRequired = Error.Forbidden("PurchaseOrder.FinanceApprovalRequired", "Only a finance approver can approve and send a purchase order.");
    /// <summary>KL-A3 (Q4): finance can't send a kitchen order the kitchen hasn't sent for approval yet.</summary>
    public static readonly Error NotSentForApproval = Error.Conflict("PurchaseOrder.NotSentForApproval", "The kitchen has not sent this purchase order for approval yet.");

    /// <summary>KL-A3: only a kitchen-raised Draft order is sent for approval.</summary>
    public static readonly Error SentForApproval = Error.Conflict("PurchaseOrder.SentForApproval", "The kitchen already sent this purchase order for approval - it can no longer be edited.");

    public static readonly Error NotKitchenDraft = Error.Conflict("PurchaseOrder.NotKitchenDraft", "Only a kitchen purchase order that is still a draft can be sent for approval.");

    public static readonly Error KitchenWarehouseOnly = Error.Forbidden("PurchaseOrder.KitchenWarehouseOnly", "The kitchen manages purchase orders for kitchen warehouses only.");

    /// <summary>NWF N2: a line made by «شراء» carries the needs it buys for (PurchaseOrderNeeds, insert-only); it stays.</summary>
    public static readonly Error LineHasNeeds = Error.Conflict("PurchaseOrder.LineHasNeeds", "This line was made for family needs; change its quantity instead of removing it.");

    public static readonly Error SameApprover = Error.Conflict("PurchaseOrder.SameApprover", "The person who made the purchase order cannot also approve it.");
}
