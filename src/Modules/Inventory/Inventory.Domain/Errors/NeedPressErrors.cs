using SharedKernel;

namespace Inventory.Domain.Errors;

/// <summary>NWF N2: the need errors Inventory's presses answer. The codes are Beneficiaries' own (one resx key each, the
/// same text on both sides); only <c>Need.NotMissing</c>, <c>Need.OnOpenOrder</c> and <c>Need.Changed</c> are new here.</summary>
internal static class NeedPressErrors
{
    public static readonly Error NotFound = Error.NotFound("Need.NotFound", "Need was not found.");
    public static readonly Error NotDraft = Error.Conflict("Need.NotDraft", "This need is final - only its notes can change.");
    public static readonly Error KindMismatch = Error.Conflict("Need.KindMismatch", "The need's type does not fit this document.");
    public static readonly Error FamilyInactive = Error.Conflict("Need.FamilyInactive", "The family is not active.");
    public static readonly Error Moved = Error.Conflict("Need.Moved", "This need was just moved to another family. Try again.");
    public static readonly Error Changed = Error.Conflict("Need.Changed", "This need changed while the press ran. Try again.");
    public static readonly Error BeneficiariesViewRequired = Error.Forbidden(
        "Need.ViewRequired", "Making a document from needs needs the permission to view beneficiaries.");

    /// <summary>What the family receives is the need's: it never changes on the waiting Draft (owner, 2026-12-22).</summary>
    public static readonly Error DocumentLocked = Error.Conflict(
        "Need.DocumentLocked", "This document was made from a need: the family, the item, the quantity and the amount can't change here. Cancel the Draft, correct the need and execute it again.");

    public static Error HasLiveDocument(string documents) =>
        Error.Conflict("Need.HasLiveDocument", "A Draft document made from this need ({0}) waits to be finished - finish or cancel it first.") with { Args = [documents] };

    public static Error Incomplete(string number, string fields) =>
        Error.Conflict("Need.Incomplete", "Need {0} is missing: {1}. Complete it first.") with { Args = [number, fields] };

    /// <summary>{0} = the free quantity now (in the warehouses the caller can use); <c>extensions.free</c> the number.</summary>
    public static Error NotAvailable(decimal free) =>
        Error.Conflict("Need.NotAvailable", "The free quantity of the item ({0}) is less than needed.") with
        {
            Args = [free.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)],
            Extensions = new Dictionary<string, object?> { ["free"] = free },
        };

    /// <summary>«شراء»: the free stock already covers the need - nothing to buy.</summary>
    public static readonly Error NotMissing = Error.Conflict("Need.NotMissing", "The free stock already covers this need; there is nothing to buy.");

    /// <summary>«شراء»: an open purchase order was already made for the need (01-product: «قيد الشراء»). {0} = its number.</summary>
    public static Error OnOpenOrder(string number) =>
        Error.Conflict("Need.OnOpenOrder", "An open purchase order ({0}) was already made for this need.") with { Args = [number] };
}
