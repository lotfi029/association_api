using SharedKernel;

namespace Inventory.Domain.Errors;

/// <summary>LR (plan §5): the lendable-unit codes.</summary>
internal static class LendableUnitErrors
{
    public static readonly Error NotFound = Error.NotFound("LendableUnit.NotFound", "Lendable unit was not found.");

    /// <summary>The compare-and-set found another status: someone changed the unit first.</summary>
    public static readonly Error StatusChanged = Error.Conflict("LendableUnit.StatusChanged", "This unit's status changed meanwhile; reload and try again.");

    public static readonly Error InvalidTransition = Error.Conflict("LendableUnit.InvalidTransition", "This change is not allowed in the unit's current status.");
    public static readonly Error ExceedsUnregisteredStock = Error.Conflict(
        "LendableUnit.ExceedsUnregisteredStock", "The quantity is more than the stock not yet registered as units in this warehouse and batch.");

    public static readonly Error SerialTaken = Error.Conflict("LendableUnit.SerialTaken", "This serial number is already used by another unit of this product.");
    public static readonly Error NoteRequired = Error.BadRequest("LendableUnit.NoteRequired", "A note is required.");
    public static readonly Error ReceiptUnitsInUse = Error.Conflict(
        "LendableUnit.ReceiptUnitsInUse", "Units created by this receipt were already lent, moved or retired; the receipt can no longer be cancelled.");

    public static readonly Error NotInWarehouse = Error.Conflict("LendableUnit.NotInWarehouse", "This unit is not in a warehouse.");
    public static readonly Error ProductNotLendable = Error.Conflict("LendableUnit.ProductNotLendable", "This product is not lendable.");

    /// <summary>LR-FIX-1: «found» is only for a device retired (or pending retirement) because it was lost.</summary>
    public static readonly Error NotLost = Error.Conflict("LendableUnit.NotLost", "This unit was not recorded as lost.");
    public static readonly Error InvalidAcquiredOn = Error.BadRequest(
        "LendableUnit.InvalidAcquiredOn", "The acquired date must be today or earlier.");
}

internal static class LendingErrors
{
    public static readonly Error NotFound = Error.NotFound("Lending.NotFound", "Lending was not found.");
    public static readonly Error ItemNotFound = Error.NotFound("Lending.ItemNotFound", "Lending line was not found.");
    public static readonly Error NotDraft = Error.Conflict("Lending.NotDraft", "This lending is not a draft.");
    public static readonly Error NotActive = Error.Conflict("Lending.NotActive", "This lending is not with the beneficiary.");
    public static readonly Error Empty = Error.BadRequest("Lending.Empty", "A lending needs at least one unit before handover.");
    public static readonly Error PledgeRequired = Error.BadRequest("Lending.PledgeRequired", "Upload the signed pledge before handover.");
    public static readonly Error InvalidPeriod = Error.BadRequest(
        "Lending.InvalidPeriod", "A fixed lending needs a return date on or after the lending date; an open lending must have none.");

    public static readonly Error InvalidPeriodChange = Error.Conflict("Lending.InvalidPeriodChange", "This period change is not allowed for this lending.");
    public static readonly Error UnitNotAvailable = Error.Conflict("Lending.UnitNotAvailable", "A unit is not available in this lending's warehouse.");
    public static readonly Error UnitDamaged = Error.Conflict("Lending.UnitDamaged", "A damaged unit cannot be lent.");
    public static readonly Error UnitAlreadyOnLending = Error.Conflict("Lending.UnitAlreadyOnLending", "This unit is already on this lending.");
    public static readonly Error FamilyNotFound = Error.BadRequest("Lending.FamilyNotFound", "Beneficiary was not found.");
    public static readonly Error FamilyInactive = Error.Conflict("Lending.FamilyInactive", "This beneficiary is inactive.");
    public static readonly Error MemberNotInFamily = Error.BadRequest("Lending.MemberNotInFamily", "This person is not in the beneficiary's household.");
    public static readonly Error MemberInactive = Error.Conflict("Lending.MemberInactive", "This person is not active.");
    public static readonly Error NeedLineNotFound = Error.BadRequest("Lending.NeedLineNotFound", "Need line was not found in this household.");
    public static readonly Error NeedLineClosed = Error.Conflict("Lending.NeedLineClosed", "This need line is closed.");
    public static readonly Error NotMainWarehouse = Error.Conflict("Lending.NotMainWarehouse", "Lending is only from main warehouses.");
    public static readonly Error HistoricalNotPermitted = Error.Forbidden(
        "Lending.HistoricalNotPermitted", "Only a manager may record a historical lending.");

    public static readonly Error InvalidLentOn = Error.BadRequest(
        "Lending.InvalidLentOn", "The lending date must be today or earlier, and not before the units were acquired.");

}

internal static class LendingReturnErrors
{
    public static readonly Error NotFound = Error.NotFound("LendingReturn.NotFound", "Lending return was not found.");
    public static readonly Error Empty = Error.BadRequest("LendingReturn.Empty", "A return needs at least one line.");
    public static readonly Error InvalidDate = Error.BadRequest(
        "LendingReturn.InvalidDate", "The return date must be on or after the lending date and not after today.");

    public static readonly Error LineNotOpen = Error.Conflict("LendingReturn.LineNotOpen", "This line is not open on this lending.");
    public static readonly Error DuplicateLine = Error.Conflict("LendingReturn.DuplicateLine", "The same line appears twice in this return.");
}

internal static class RetirementErrors
{
    public static readonly Error NotFound = Error.NotFound("Retirement.NotFound", "Retirement request was not found.");
    public static readonly Error Empty = Error.BadRequest("Retirement.Empty", "A retirement request needs at least one line.");
    public static readonly Error UnitNotEligible = Error.Conflict(
        "Retirement.UnitNotEligible", "This unit cannot be retired now (on loan, retired, or already pending).");

    public static readonly Error InsufficientStock = Error.Conflict(
        "Retirement.InsufficientStock", "The quantity is more than the available stock of this batch in the warehouse.");

    public static readonly Error SelfApproval = Error.Conflict("Retirement.SelfApproval", "The requester cannot decide their own retirement request.");
    public static readonly Error NotPending = Error.Conflict("Retirement.NotPending", "This retirement request is not pending.");
    public static readonly Error DetailsRequired = Error.BadRequest("Retirement.DetailsRequired", "Details are required for this reason.");
    public static readonly Error DecisionNoteRequired = Error.BadRequest("Retirement.DecisionNoteRequired", "A note is required to reject.");
    public static readonly Error OnlyRequesterCancels = Error.Conflict("Retirement.OnlyRequesterCancels", "Only the requester can cancel this request.");
    public static readonly Error WarehouseMismatch = Error.Conflict("Retirement.WarehouseMismatch", "Every line must be in the request's warehouse.");
    public static readonly Error LendableQuantityLine = Error.BadRequest(
        "Retirement.LendableQuantityLine", "A lendable product is retired by unit, not by quantity.");

    /// <summary>LR-FIX-1: a lost device's line is final - it can only be approved; a found device comes back by «found».</summary>
    public static readonly Error LostLineFinal = Error.Conflict(
        "Retirement.LostLineFinal", "This request holds a lost device; it can only be approved. A device found later is recorded as found.");

    /// <summary>LR-FIX-1: a request raised by a return is decided by approve or reject, never cancelled.</summary>
    public static readonly Error FromReturn = Error.Conflict(
        "Retirement.FromReturn", "This request was raised by a return; approve or reject it.");
}

/// <summary>INV2-S6: codes the lending screens kept from the deleted document error classes. The code strings are unchanged
/// (a code a client already sees is never renamed); only their home moved.</summary>
internal static class LendingLegacyCodes
{
    /// <summary>A pledge file whose bytes don't match its extension (was <c>DistributionErrors.ProofContentMismatch</c>).</summary>
    public static readonly Error ProofContentMismatch = Error.BadRequest(
        "Distribution.ProofContentMismatch", "The proof file's content does not match its extension.");

    /// <summary>An opening loan's donor was not found (was <c>ReceivingErrors.SupplierNotFound</c>).</summary>
    public static readonly Error SupplierNotFound = Error.BadRequest("Receipt.SupplierNotFound", "Supplier was not found.");

    /// <summary>A retirement quantity line on a whole-unit product (was <c>ReturnErrors.QuantityMustBeInteger</c>).</summary>
    public static readonly Error QuantityMustBeInteger = Error.BadRequest(
        "Return.QuantityMustBeInteger", "This product's unit does not allow fractional quantities.");
}

/// <summary>INV2-S6: the open kitchen request reads (was <c>KitchenIssueErrors.KitchenRequestNotFound</c>, same code).</summary>
internal static class KitchenRequestErrors
{
    public static readonly Error NotFound = Error.NotFound("KitchenRequest.NotFound", "Kitchen material request was not found.");
}
