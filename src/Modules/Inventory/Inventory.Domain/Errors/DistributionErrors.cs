using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class DistributionErrors
{
    public static readonly Error NotFound = Error.NotFound("Distribution.NotFound", "Distribution was not found.");
    public static readonly Error ItemNotFound = Error.NotFound("Distribution.ItemNotFound", "Distribution line was not found.");
    public static readonly Error NotDraft = Error.Conflict("Distribution.NotDraft", "This distribution is not a draft; it can no longer be edited.");

    /// <summary>RV2 (X-L1): the proof file's bytes don't match its extension (e.g. an executable renamed .pdf).</summary>
    public static readonly Error ProofContentMismatch = Error.BadRequest(
        "Distribution.ProofContentMismatch", "The proof file's content does not match its extension.");
    public static readonly Error NotConfirmed = Error.Conflict("Distribution.NotConfirmed", "This distribution is not confirmed.");

    /// <summary>RV3 (INV-F1): goods returned against this distribution are already back in stock - cancelling it too would
    /// put them there twice. A Draft return can be discarded first.</summary>
    public static readonly Error HasReturns = Error.Conflict(
        "Distribution.HasReturns", "Goods were returned against this distribution; it can no longer be cancelled.");

    /// <summary>RV3 (INV-F4): two Active needs of the beneficiary cover this product on the distribution date.</summary>
    public static readonly Error NeedAmbiguous = Error.Conflict(
        "Distribution.NeedAmbiguous", "More than one active need covers this product on this date; pick the need on the line.");
    public static readonly Error NoItems = Error.Conflict("Distribution.NoItems", "A distribution needs at least one line before it can be confirmed.");

    public static readonly Error BeneficiaryNotFound = Error.BadRequest("Distribution.BeneficiaryNotFound", "Beneficiary was not found.");
    public static readonly Error BeneficiaryInactive = Error.Conflict("Distribution.BeneficiaryInactive", "This beneficiary is inactive; new distributions are not permitted.");
    public static readonly Error ProductNotFound = Error.BadRequest("Distribution.ProductNotFound", "Product was not found.");
    public static readonly Error ProductInactive = Error.Conflict("Distribution.ProductInactive", "One or more products on this distribution are inactive.");
    public static readonly Error WarehouseInactive = Error.Conflict("Distribution.WarehouseInactive", "This warehouse is inactive.");

    public static readonly Error NeedNotFound = Error.BadRequest("Distribution.NeedNotFound", "Need was not found.");
    public static readonly Error NeedBeneficiaryMismatch = Error.BadRequest("Distribution.NeedBeneficiaryMismatch", "This need does not belong to the distribution's beneficiary.");
    public static readonly Error NeedProductMismatch = Error.BadRequest("Distribution.NeedProductMismatch", "This need is for a different product.");

    public static readonly Error InsufficientStock = Error.Conflict("Distribution.InsufficientStock", "Insufficient stock is available in this warehouse.");
    public static readonly Error BatchExpired = Error.Conflict("Distribution.BatchExpired", "An allocated batch is expired as of the distribution date.");
    public static readonly Error QuantityMustBeInteger = Error.BadRequest("Distribution.QuantityMustBeInteger", "This product's unit does not allow fractional quantities.");
    public static readonly Error DateInFuture = Error.BadRequest("Distribution.DateInFuture", "The distribution date cannot be in the future.");
    public static readonly Error ProofRequired = Error.Conflict("Distribution.ProofRequired", "Proof of receipt is required before this distribution can be confirmed.");

    /// <summary>INV-FIX-3/M14. Parameterized - names the remaining quantity - so a rejected
    /// caller knows exactly how far over they are, not just that they are. RV6 (INV-F12): an
    /// Error.Args template - the resx text carries the number as {0}. Used only when no override was even attempted (see <see cref="OverrideEntitlementNotPermitted"/>/
    /// <see cref="OverrideReasonRequired"/> for the two override-attempted shapes).</summary>
    public static Error EntitlementExceeded(decimal remaining) => Error.Conflict(
        "Distribution.EntitlementExceeded", "This line exceeds the need's remaining entitlement for the current period ({0} remaining).")
        with
    { Args = [remaining.ToString(System.Globalization.CultureInfo.InvariantCulture)] }; // RV6 (INV-F12)

    /// <summary>Fires when the caller supplied an <c>EntitlementOverrideReason</c> - a clear
    /// override attempt - but does not hold <c>Inventory.Distributions.OverrideEntitlement</c>.</summary>
    public static readonly Error OverrideEntitlementNotPermitted = Error.Forbidden(
        "Distribution.OverrideEntitlementNotPermitted", "You do not hold permission to override the entitlement guard.");

    /// <summary>INV-FIX-3/M14. The caller holds the override permission but supplied no reason -
    /// its own code, distinct from <see cref="EntitlementExceeded"/> (no override attempted at
    /// all) and <see cref="OverrideEntitlementNotPermitted"/> (attempted without the
    /// permission).</summary>
    public static readonly Error OverrideReasonRequired = Error.BadRequest(
        "Distribution.OverrideReasonRequired", "A reason is required to override the entitlement guard.");

    public static readonly Error OverrideAllocationNotPermitted = Error.Forbidden(
        "Distribution.OverrideAllocationNotPermitted", "You do not hold permission to override batch allocation.");

    public static readonly Error BatchNotFound = Error.BadRequest("Distribution.BatchNotFound", "Batch was not found for this product.");
    public static readonly Error AlreadyMovedOn = Error.Conflict(
        "Distribution.AlreadyMovedOn", "Some of this distribution's stock has already moved on; cancellation is not possible.");

    public static readonly Error NoProof = Error.Conflict("Distribution.NoProof", "This distribution has no proof of receipt attached.");

    /// <summary>KS-A1 (S4): beneficiary distributions never use a kitchen store.</summary>
    public static readonly Error WarehouseIsKitchenStore = Error.BadRequest(
        "Distribution.WarehouseIsKitchenStore", "A kitchen store cannot be used for beneficiary distributions.");

    /// <summary>DS-A (A8/A10/A11): not enough stock from the distribution's chosen source (a supplier
    /// or donor, or the association's unattributed stock) in this warehouse.</summary>
    public static readonly Error InsufficientStockFromSource = Error.Conflict(
        "Distribution.InsufficientStockFromSource", "The quantity available from this source in this warehouse is not enough.");

    /// <summary>DS-A (A9/A10/A11): an explicitly chosen batch does not belong to the distribution's source.</summary>
    public static readonly Error OverrideBatchNotFromSource = Error.Conflict(
        "Distribution.OverrideBatchNotFromSource", "The chosen batch is not from the distribution's source.");

    /// <summary>FIX-3 (C2): an overridden line's batch is not in the distribution's warehouse, or has expired.</summary>
    public static readonly Error OverrideBatchNotInWarehouse = Error.Conflict(
        "Distribution.OverrideBatchNotInWarehouse", "A chosen batch is not in the distribution's warehouse (or has expired); choose the batch again.");

    /// <summary>FIX-3 follow-up: an overridden line's batch is in the warehouse and in date, but no longer holds what the
    /// overridden lines need (another document took from it after the line was added).</summary>
    public static readonly Error OverrideBatchInsufficient = Error.Conflict(
        "Distribution.OverrideBatchInsufficient", "A chosen batch no longer holds enough for its lines; lower the quantity or choose another batch.");

    /// <summary>INV-FIX-1/H9/C11. Confirm's own FEFO re-run (against current stock, for every
    /// non-overridden line) came up short - the total requested for this (product, need) group
    /// must equal the draft's own, never silently shrink. An Error.Args template with a resx
    /// entry (RV6, INV-F12); distinct from the fixed-text <see cref="InsufficientStock"/>
    /// used by the per-line checks.</summary>
    public static Error InsufficientStockForReallocation(Guid productId, decimal shortfall) => Error.Conflict(
        "Distribution.InsufficientStockForReallocation",
        "Re-allocating product {0} at confirmation came up {1} short of what this distribution's lines request.")
        with
    { Args = [productId.ToString(), shortfall.ToString(System.Globalization.CultureInfo.InvariantCulture)] }; // RV6 (INV-F12)
}
