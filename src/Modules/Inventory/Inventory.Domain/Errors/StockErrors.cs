using SharedKernel;

namespace Inventory.Domain.Errors;

/// <summary>INV3 P3: the stock engine and the five documents (WORKFLOWS §0-§10).</summary>
internal static class StockErrors
{
    /// <summary>Args: item, warehouse, available, requested (stock unit).</summary>
    public static Error Insufficient(string item, string warehouse, decimal available, decimal requested) => Error.Conflict(
        "Stock.Insufficient", "Not enough stock of {0} in {1}: available {2}, requested {3}.") with
    { Args = [item, warehouse, Format(available), Format(requested)] };

    public static readonly Error InsufficientPlain = Error.Conflict("Stock.Insufficient", "Not enough stock.");

    public static readonly Error DocNotFound = Error.NotFound("Doc.NotFound", "The document was not found.");

    /// <summary>INV3-W AF-8: the <c>If-Match</c> version is not the document's current one (someone saved it since).</summary>
    public static readonly Error DocStale = Error.Conflict("Doc.Stale", "The document was changed by someone else. Reload it.");

    public static readonly Error DocVersionInvalid = Error.BadRequest("Doc.VersionInvalid", "The If-Match version is not valid.");
    public static readonly Error DocNotDraft = Error.Conflict("Doc.NotDraft", "Only a draft document can be changed.");
    public static readonly Error DocNotSubmitted = Error.Conflict("Doc.NotSubmitted", "Only a submitted document can do this.");
    public static readonly Error DocNotCancelled = Error.Conflict("Doc.NotCancelled", "Only a cancelled document can be amended.");
    public static readonly Error DocNotInTransit = Error.Conflict("Doc.NotInTransit", "The transfer is not in transit.");
    public static readonly Error DocNoLines = Error.BadRequest("Doc.NoLines", "The document has no lines.");
    public static readonly Error DocDuplicateItem = Error.BadRequest("Doc.DuplicateItem", "An item appears on two lines.");
    public static readonly Error DocHasReturns = Error.Conflict("Doc.HasReturns", "A submitted return points to this document; cancel it first.");
    public static readonly Error DocAlreadyAmended = Error.Conflict("Doc.AlreadyAmended", "This document was already amended.");
    public static readonly Error DocTypeMismatch = Error.BadRequest("Doc.TypeMismatch", "This action does not fit the document type.");
    public static readonly Error DocWarehouseRequired = Error.BadRequest("Doc.WarehouseRequired", "The document needs its warehouse(s).");
    public static readonly Error DocReasonRequired = Error.BadRequest("Doc.ReasonRequired", "A reason is required.");
    public static readonly Error DocPostingDateInFuture = Error.BadRequest("Doc.PostingDateInFuture", "The posting date can't be in the future.");
    public static readonly Error DocLineNotFound = Error.NotFound("Doc.LineNotFound", "The line was not found.");

    // INV3 P6: the attachment errors and the kitchen-store rule moved here from the INV2 entry errors (new codes - the V3
    // web is new, nothing reads the old ones).
    public static readonly Error DocAttachmentNotFound = Error.NotFound("Doc.AttachmentNotFound", "The attachment was not found.");
    public static readonly Error DocAttachmentContentMismatch = Error.BadRequest("Doc.AttachmentContentMismatch", "The file content does not match its extension.");
    public static readonly Error DocAttachmentNotAllowed = Error.Conflict("Doc.AttachmentNotAllowed", "A proof can be attached or removed only while the document is a draft.");
    public static readonly Error IssueFromKitchenStore = Error.BadRequest("Issue.FromKitchenStore", "Goods cannot be issued to a family from a kitchen store.");

    public static readonly Error ItemInactive = Error.BadRequest("Doc.ItemInactive", "The item is inactive.");

    public static readonly Error OpeningBalanceItemHasHistory = Error.Conflict(
        "OpeningBalance.ItemHasHistory", "The item already has stock movements in this warehouse.");

    public static readonly Error ReceiptSupplierRequired = Error.BadRequest("Receipt.SupplierRequired", "A purchase receipt needs its supplier or donor.");
    public static readonly Error ReceiptSupplierNotFound = Error.BadRequest("Receipt.SupplierNotFound", "The supplier was not found.");
    public static readonly Error ReceiptSupplierInactive = Error.BadRequest("Supplier.Inactive", "The supplier is inactive.");
    public static readonly Error ReceiptSupplierNotVendor = Error.BadRequest("Receipt.SupplierNotVendor", "A purchase is from a vendor.");
    public static readonly Error ReceiptSupplierIsVendor = Error.BadRequest("Receipt.SupplierIsVendor", "A donation is from a donor, not a vendor.");
    public static readonly Error ReceiptDonationRateRequired = Error.BadRequest("Receipt.DonationRateRequired", "A donation line needs its estimated value (more than zero).");
    public static readonly Error ReceiptRateRequired = Error.BadRequest("Receipt.RateRequired", "A receipt line needs its rate.");
    public static readonly Error ReceiptPurchaseOrderMismatch = Error.BadRequest("Receipt.PurchaseOrderMismatch", "The purchase order is not open for this warehouse and supplier.");
    public static readonly Error ReceiptExceedsPo = Error.Conflict("Receipt.ExceedsPo", "More than the order's remaining quantity is received.");
    public static readonly Error ReceiptSerialCountMismatch = Error.BadRequest("Receipt.SerialCountMismatch", "A lending item needs one serial per unit (or auto-number).");
    public static readonly Error ReceiptUnitsInUse = Error.Conflict("Receipt.UnitsInUse", "Units from this document were moved or lent; it can't be cancelled.");

    public static readonly Error IssueFamilyRequired = Error.BadRequest("Issue.FamilyRequired", "An issue to a family names the family.");
    public static readonly Error IssueFamilyNotFound = Error.BadRequest("Issue.FamilyNotFound", "The family was not found.");
    public static readonly Error IssueFamilyInactive = Error.BadRequest("Family.Inactive", "The family is inactive.");
    public static readonly Error IssueBeneficiaryNotInFamily = Error.BadRequest("Issue.BeneficiaryNotInFamily", "The person is not a member of this family.");
    public static readonly Error IssueSponsorNotAvailable = Error.BadRequest("Issue.SponsorNotAvailable", "An issue to a sponsor is created only from a sponsorship order.");
    public static readonly Error IssueKitchenNotAvailable = Error.BadRequest("Issue.KitchenNotAvailable", "Issuing to a kitchen is not available yet.");

    /// <summary>KV2 (ADR-KV2-1): a kitchen waste / consumption asks for more than the kitchen store holds (item, needed, available).</summary>
    public static readonly Error KitchenReturnTargetInvalid = Error.Conflict(
        "KitchenStock.ReturnTargetInvalid", "Kitchen materials can be returned only to an active main warehouse.");
    public static readonly Error KitchenStoreMismatch = Error.Conflict("KitchenStock.StoreMismatch", "The warehouse is not this kitchen's store.");
    public static readonly Error KitchenPurchaseNotReceivable = Error.Conflict(
        "KitchenStock.PurchaseNotReceivable", "The purchase order is not sent, or it is not delivered to this kitchen's store.");
    public static readonly Error KitchenTransferSourceInvalid = Error.Conflict("KitchenStock.TransferSourceInvalid", "A transfer into the kitchen store comes from an active main warehouse.");
    public static readonly Error KitchenStoreInsufficient = Error.Conflict("KitchenStock.Insufficient", "The kitchen store doesn't hold enough of {0}: needed {1}, available {2}.");
    public static readonly Error IssueProofRequired = Error.BadRequest("Issue.ProofRequired", "Attach a proof of receipt before submitting.");
    public static readonly Error IssueItemIsLendable = Error.BadRequest("Issue.ItemIsLendable", "A lending item is lent, not issued.");

    public static readonly Error TransferSameWarehouse = Error.BadRequest("Transfer.SameWarehouse", "The source and target warehouses must differ.");
    public static readonly Error TransferShortfallReasonRequired = Error.BadRequest("Transfer.ShortfallReasonRequired", "A reason is required when less is received than sent.");
    public static readonly Error TransferReceivedExceedsSent = Error.BadRequest("Transfer.ReceivedExceedsSent", "More is received than was sent.");
    public static readonly Error TransferUnitsRequired = Error.BadRequest("Transfer.UnitsRequired", "A lending item moves picked units: one per stock unit, Available in the source warehouse.");
    public static readonly Error TransferLendingOneStepOnly = Error.BadRequest(
        "Transfer.LendingOneStepOnly", "Lending units move only between warehouses that don't require receiving.");

    public static readonly Error TransferNeedsTwoStep = Error.Conflict("Transfer.NotTwoStep", "The target warehouse doesn't require receiving; submit the transfer.");
    public static readonly Error TransferNeedsReceive = Error.Conflict("Transfer.TwoStep", "The target warehouse requires receiving; dispatch the transfer.");

    public static readonly Error AdjustmentItemIsLendable = Error.BadRequest("Adjustment.ItemIsLendable", "A lending item is adjusted by retirement, found or an opening balance.");
    public static readonly Error AdjustmentStockChanged = Error.Conflict("Adjustment.StockChanged", "Stock moved since the lines were loaded; load them again.");
    public static readonly Error AdjustmentNeedsApproval = Error.Forbidden("Adjustment.NeedsApproval", "This adjustment's value is above the approval threshold.");
    public static readonly Error AdjustmentTooManyItems = Error.Conflict("Adjustment.TooManyItems", "More than 2,000 items would be loaded; choose an item group.");
    public static readonly Error AdjustmentCountedRequired = Error.BadRequest("Adjustment.CountedRequired", "Enter at least one counted quantity.");

    public static readonly Error ReturnExceedsOriginal = Error.Conflict("Return.ExceedsOriginal", "More is returned than is left on the original.");
    public static readonly Error ReturnItemIsLendable = Error.BadRequest("Return.ItemIsLendable", "A lending item goes back to a donor through retirement.");
    public static readonly Error ReturnOriginalNotSubmitted = Error.Conflict("Doc.ReturnOriginalNotSubmitted", "The original document is no longer submitted; the return can't be submitted.");
    public static readonly Error ReturnWarehouseMismatch = Error.Conflict("Doc.ReturnWarehouseMismatch", "A return keeps the original document's warehouse.");
    public static readonly Error ReceiptLineNotOnOrder = Error.BadRequest("Receipt.LineNotOnOrder", "A receipt line names a purchase order line of another order or item.");
    public static readonly Error ReturnLineNotOnOriginal = Error.BadRequest("Return.LineNotOnOriginal", "A return line must point at a line of the original document.");

    private static string Format(decimal value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
}
