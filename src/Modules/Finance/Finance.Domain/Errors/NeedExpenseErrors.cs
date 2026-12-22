using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>NWF N3: the need errors the expense press answers. The codes are Beneficiaries' own (one resx key each, shared
/// with Inventory's presses), except <c>Need.DocumentLocked</c> (also on both sides).</summary>
internal static class NeedExpenseErrors
{
    public static readonly Error NotFound = Error.NotFound("Need.NotFound", "Need was not found.");
    public static readonly Error NotDraft = Error.Conflict("Need.NotDraft", "This need is final - only its notes can change.");
    public static readonly Error KindMismatch = Error.Conflict("Need.KindMismatch", "The need's type does not fit this document.");
    public static readonly Error FamilyInactive = Error.Conflict("Need.FamilyInactive", "The family is not active.");
    public static readonly Error Moved = Error.Conflict("Need.Moved", "This need was just moved to another family. Try again.");
    public static readonly Error Changed = Error.Conflict("Need.Changed", "This need changed while the press ran. Try again.");
    public static readonly Error BeneficiariesViewRequired = Error.Forbidden(
        "Need.ViewRequired", "Making a document from needs needs the permission to view beneficiaries.");

    /// <summary>Only who may read accounts chooses one; the need's own account needs no such permission.</summary>
    public static readonly Error AccountChoiceForbidden = Error.Forbidden(
        "Need.AccountChoiceForbidden", "Choosing another account needs the permission to view the financial movements.");

    /// <summary>What the family receives is the need's: it never changes on the waiting Draft (owner, 2026-12-22).</summary>
    public static readonly Error DocumentLocked = Error.Conflict(
        "Need.DocumentLocked", "This document was made from a need: the family, the item, the quantity and the amount can't change here. Cancel the Draft, correct the need and execute it again.");

    public static Error HasLiveDocument(string documents) =>
        Error.Conflict("Need.HasLiveDocument", "A Draft document made from this need ({0}) waits to be finished - finish or cancel it first.") with { Args = [documents] };

    public static Error Incomplete(string number, string fields) =>
        Error.Conflict("Need.Incomplete", "Need {0} is missing: {1}. Complete it first.") with { Args = [number, fields] };
}
