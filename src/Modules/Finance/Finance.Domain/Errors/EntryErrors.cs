using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>Rev. 2: simple entries «التسويات البسيطة» and the settlement of their open amounts. Every code has an entry in
/// both resx files.</summary>
internal static class EntryErrors
{
    public static readonly Error NotFound = Error.NotFound("Entry.NotFound", "The entry was not found.");

    public static readonly Error NotEditable = Error.Conflict("Entry.NotEditable", "Only a Draft entry can be changed.");

    public static readonly Error InvalidTransition = Error.Conflict("Entry.InvalidTransition", "The entry is not in a status that allows this action.");

    public static readonly Error SelfApproval = Error.Conflict("Entry.SelfApproval", "The person who created the entry cannot approve it.");

    /// <summary>E4: refused while <c>Finance.Entries.OpeningBalancesUntil</c> is not set, or after it.</summary>
    public static readonly Error OpeningClosed = Error.Conflict("Entry.OpeningClosed", "Opening balances are closed for this date.");

    /// <summary>A settlement above what is still open (pending settlements counted).</summary>
    public static readonly Error OverSettled = Error.Conflict("Entry.OverSettled", "The amount is more than what is still open on the entry.");

    /// <summary>An entry with settlements cannot be reversed - reverse the settlements first.</summary>
    public static readonly Error HasSettlements = Error.Conflict("Entry.HasSettlements", "The entry has settlements; reverse them first.");

    /// <summary>association_docs#140: a loan's write-off is reversed on the loan, in one step - never by a mirror entry.</summary>
    public static readonly Error WriteOffOnLoan = Error.Conflict(
        "Entry.WriteOffOnLoan", "This entry wrote off a loan; reverse the write-off on the loan itself.");

    public static readonly Error InvalidPlaces = Error.BadRequest("Entry.InvalidPlaces", "These places cannot be used together for this template.");

    /// <summary>R2-FIX-1 (I-3): E4/E6 refuse a user-chosen <c>Assets</c> or <c>Loans</c> place - no register reads them.
    /// Existing loans are opening loans. RAP (2026-12): the hint to an opening asset left with fixed assets.</summary>
    public static readonly Error SystemPlaceNotAllowed = Error.BadRequest(
        "Entry.SystemPlaceNotAllowed", "Assets and Loans cannot be chosen as an entry place; enter an existing loan instead.");

    public static readonly Error CategoryMismatch = Error.Conflict("Entry.CategoryMismatch", "The category does not fit the place, the direction or the fund.");

    public static readonly Error RetypeExceedsOriginal = Error.Conflict("Entry.RetypeExceedsOriginal", "The amount is more than what is left of the original document to retype.");

    public static readonly Error AttachmentRequired = Error.Conflict("Entry.AttachmentRequired", "This entry needs an attachment before it is submitted.");

    /// <summary>E5 and E6 need <c>Finance.Entries.Free</c>; E7 is the system's (payroll) only.</summary>
    public static readonly Error NotPermitted = Error.Forbidden("Entry.NotPermitted", "You do not hold permission for this kind of entry.");

    /// <summary>E3: the related document must be an approved, not reversed income or expense of a normal category.</summary>
    public static readonly Error RelatedInvalid = Error.Conflict("Entry.RelatedInvalid", "The document to retype must be an approved income or expense.");

    /// <summary>E5: the source must be an approved OwedToUs entry of the same fund with enough still open.</summary>
    public static readonly Error SourceInvalid = Error.Conflict("Entry.SourceInvalid", "The amount to forgive must come from an approved amount owed to us.");

    /// <summary>A settling document: the entry must be approved, of the right side (an expense pays WeOwe, an income
    /// collects OwedToUs) and of the document's fund.</summary>
    public static readonly Error SettlementInvalid = Error.Conflict("Entry.SettlementInvalid", "The document cannot settle this entry.");
}
