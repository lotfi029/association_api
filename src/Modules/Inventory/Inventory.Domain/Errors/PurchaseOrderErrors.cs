using SharedKernel;

namespace Inventory.Domain.Errors;

/// <summary>KS-A2 (P8/P9/P15).</summary>
internal static class PurchaseOrderErrors
{
    public static readonly Error NotFound = Error.NotFound("PurchaseOrder.NotFound", "Purchase order was not found.");
    public static readonly Error LineNotFound = Error.NotFound("PurchaseOrder.LineNotFound", "Purchase order line was not found.");
    public static readonly Error NotEditable = Error.Conflict("PurchaseOrder.NotEditable", "This purchase order can no longer be changed.");
    public static readonly Error SupplierRequired = Error.BadRequest("PurchaseOrder.SupplierRequired", "Choose a supplier before sending the purchase order.");
    public static readonly Error HasReceipts = Error.Conflict("PurchaseOrder.HasReceipts", "A purchase order with receipts cannot be cancelled.");
    public static readonly Error NoLines = Error.Conflict("PurchaseOrder.NoLines", "A purchase order needs at least one line before it is sent.");
    public static readonly Error DuplicateProduct = Error.Conflict("PurchaseOrder.DuplicateProduct", "This product is already on the purchase order.");
    public static readonly Error ProductNotFound = Error.BadRequest("PurchaseOrder.ProductNotFound", "Product was not found.");
    public static readonly Error SupplierNotFound = Error.BadRequest("PurchaseOrder.SupplierNotFound", "Supplier was not found or is inactive.");
}
