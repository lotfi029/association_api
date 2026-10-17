using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class ReturnErrors
{
    /// <summary>RV3 (INV-F1): a cancelled source already gave its goods back.</summary>
    public static readonly Error SourceNotConfirmed = Error.Conflict("Return.SourceNotConfirmed", "The source distribution is not confirmed (it was cancelled); nothing can be returned against it.");

    /// <summary>RV3 (INV-F5): FR-UOM-002.</summary>
    public static readonly Error QuantityMustBeInteger = Error.BadRequest("Return.QuantityMustBeInteger", "This product's unit does not allow fractional quantities.");

    public static readonly Error NotFound = Error.NotFound("Return.NotFound", "Stock return was not found.");
    public static readonly Error ItemNotFound = Error.NotFound("Return.ItemNotFound", "Return line was not found.");
    public static readonly Error NotDraft = Error.Conflict("Return.NotDraft", "This return is not a draft; it can no longer be edited.");
    public static readonly Error NotConfirmed = Error.Conflict("Return.NotConfirmed", "This return is not confirmed.");
    public static readonly Error NoItems = Error.Conflict("Return.NoItems", "A return needs at least one line before it can be confirmed.");
    public static readonly Error BeneficiaryNotFound = Error.BadRequest("Return.BeneficiaryNotFound", "Beneficiary was not found.");

    /// <summary>BS-A4: a new return must name an active beneficiary.</summary>
    public static readonly Error BeneficiaryInactive = Error.Conflict("Return.BeneficiaryInactive", "This beneficiary is inactive.");
    public static readonly Error SupplierNotFound = Error.BadRequest("Return.SupplierNotFound", "Supplier was not found.");
    public static readonly Error ProductNotFound = Error.BadRequest("Return.ProductNotFound", "Product was not found.");
    public static readonly Error BatchNotFound = Error.BadRequest("Return.BatchNotFound", "Batch was not found for this product.");

    public static readonly Error ExceedsDistributedQuantity = Error.Conflict(
        "Return.ExceedsDistributedQuantity", "This return exceeds what the beneficiary was distributed of this product.");

    public static readonly Error InsufficientStock = Error.Conflict("Return.InsufficientStock", "Insufficient stock is available to return to the supplier.");

    /// <summary>INV-FIX-1/H5. Previously this shape reached <see
    /// cref="Returns.StockReturn.Create"/> unchecked and threw <see cref="ArgumentException"/> -
    /// a caller-triggerable 500 for a shape a real client can send by hand (e.g. a
    /// <c>supplierId</c> alongside a <c>FromBeneficiary</c> direction, or a
    /// <c>sourceDistributionId</c> on a <c>ToSupplier</c> return).</summary>
    public static readonly Error PartyMismatch = Error.BadRequest(
        "Return.PartyMismatch", "Exactly one of beneficiary or supplier may be set, matching the direction; sourceDistributionId only applies to a FromBeneficiary return.");

    /// <summary>INV-FIX-1/H5. <c>sourceDistributionId</c> must reference an existing, Confirmed
    /// distribution, in the caller's own warehouse scope, for the SAME beneficiary and warehouse
    /// as this return - deliberately one shared code covering "does not exist," "out of scope,"
    /// and "belongs to a different beneficiary/warehouse," matching this module's own
    /// NotFound-never-Forbidden convention: an out-of-scope distribution id must be
    /// indistinguishable from one that doesn't exist.</summary>
    public static readonly Error SourceDistributionInvalid = Error.Conflict(
        "Return.SourceDistributionInvalid", "sourceDistributionId does not reference a Confirmed distribution to the same beneficiary and warehouse.");
}
