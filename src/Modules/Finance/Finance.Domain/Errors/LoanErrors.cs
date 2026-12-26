using System.Globalization;
using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>Rev. 2: interest-free loans. Arabic texts follow the association's sheet where it has one. Every code has an
/// entry in both resx files.</summary>
internal static class LoanErrors
{
    public static readonly Error NotFound = Error.NotFound("Loan.NotFound", "The loan was not found.");

    public static readonly Error BorrowerNotFound = Error.NotFound("Loan.BorrowerNotFound", "The borrower was not found.");

    public static readonly Error BorrowerInactive = Error.Conflict("Loan.BorrowerInactive", "The borrower is inactive.");

    public static readonly Error ProductNotFound = Error.NotFound("Loan.ProductNotFound", "The funding type was not found.");

    public static readonly Error ProductInactive = Error.Conflict("Loan.ProductInactive", "The funding type is inactive.");

    /// <summary>SR-5.5: a funding type used by a loan never changes - copy it into a new type instead.</summary>
    public static readonly Error ProductLocked = Error.Conflict("Loan.ProductLocked", "The funding type is used by a loan and cannot be changed; copy it instead.");

    public static readonly Error CenterNotFound = Error.NotFound("Loan.CenterNotFound", "The center was not found.");

    public static readonly Error CenterInactive = Error.Conflict("Loan.CenterInactive", "The center is inactive.");

    public static readonly Error VillageNotFound = Error.NotFound("Loan.VillageNotFound", "The village was not found.");

    public static readonly Error VillageInactive = Error.Conflict("Loan.VillageInactive", "The village is inactive.");

    public static readonly Error VillageNotInCenter = Error.BadRequest("Loan.VillageNotInCenter", "The village does not belong to the chosen center.");

    public static readonly Error ProjectNotFound = Error.NotFound("Loan.ProjectNotFound", "The project was not found.");

    public static readonly Error ProjectInactive = Error.Conflict("Loan.ProjectInactive", "The project is inactive.");

    /// <summary>A name already used in the same list (an active center or project, a village in its center, a funding type).</summary>
    public static readonly Error NameTaken = Error.Conflict("Loan.NameTaken", "The name is already used.");

    /// <summary>SR-5.6: the national ID belongs to another borrower; <c>borrowerId</c> in the problem names them.</summary>
    public static Error NationalIdTaken(Guid existingBorrowerId) =>
        Error.Conflict("Loan.NationalIdTaken", "The national ID belongs to another borrower.") with
        {
            Extensions = new Dictionary<string, object?> { ["borrowerId"] = existingBorrowerId },
        };

    public static readonly Error FundMissing = Error.Conflict("Loan.FundMissing", "The interest-free loan fund is missing or inactive.");

    /// <summary>D-R2-6: a concurrent loan waits for a manager before payout.</summary>
    public static readonly Error NeedsManagerApproval = Error.Conflict(
        "Loan.NeedsManagerApproval", "The borrower already has a loan; a manager must approve this one before payout.");

    public static readonly Error SelfApproval = Error.Conflict("Loan.SelfApproval", "The person who registered the loan cannot approve it.");

    public static readonly Error NotPayable = Error.Conflict("Loan.NotPayable", "The loan is not in a status that allows a payout.");

    public static readonly Error AccountNotInLoanFund = Error.Conflict("Loan.AccountNotInLoanFund", "The account is not an account of the loan fund.");

    public static readonly Error InvalidTransition = Error.Conflict("Loan.InvalidTransition", "The loan is not in a status that allows this action.");

    /// <summary>The sheet's «بدون نوع تمويل»: no active loan to collect from.</summary>
    public static readonly Error NotActive = Error.Conflict("Loan.NotActive", "The borrower has no active loan.");

    public static readonly Error NotPaidOut = Error.Conflict("Loan.NotPaidOut", "The loan's payout is not approved yet.");

    /// <summary>The sheet's «زيادة عن عدد الأقساط»: the remaining balance (net of pending collections) is the argument.</summary>
    public static Error Overpaid(decimal remaining) =>
        Error.Conflict("Loan.Overpaid", $"More than the remaining installments; only {remaining:0.00} remains.") with
        {
            Args = [remaining.ToString("0.00", CultureInfo.InvariantCulture)],
        };

    /// <summary>R2-FIX-2 (F-2): a collection of an opening loan dated before the loan was entered (its
    /// <c>OpeningAsOfDate</c>, the argument) - the collected-so-far already covers that period. BS-A6 (R11): a fixed
    /// <c>{0}</c> template with a resx entry - the detail shows the date as dd/MM/yyyy, the <c>args</c> member keeps it ISO.</summary>
    public static Error CollectionBeforeOpening(DateOnly asOf) =>
        Error.BadRequest("Loan.CollectionBeforeOpening", "The collection date is before the opening loan's entry date ({0}).") with
        {
            Args = [asOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)],
        };

    /// <summary>R2-FIX-2 (F-3, D-7): a collection of a written-off loan is reversed only after the write-off itself.</summary>
    public static readonly Error ReverseWriteOffFirst = Error.Conflict(
        "Loan.ReverseWriteOffFirst", "The loan is written off; reverse the write-off first, then the collection.");

    public static readonly Error HasCollections = Error.Conflict(
        "Loan.HasCollections", "The loan has collections; reverse them before reversing the payout.");

    public static readonly Error HasPendingCollections = Error.Conflict(
        "Loan.HasPendingCollections", "The loan has collections waiting for approval.");

    /// <summary>§3.3: the remaining balance changed between the write-off request and its approval.</summary>
    public static readonly Error WriteOffStale = Error.Conflict(
        "Loan.WriteOffStale", "The remaining balance changed since the write-off was requested; request it again.");

    /// <summary>association_docs#140: no such write-off on this loan.</summary>
    public static readonly Error WriteOffNotFound = Error.NotFound("Loan.WriteOffNotFound", "The write-off was not found.");

    /// <summary>association_docs#140: a write-off entry from before the one-step write-off still waits on this loan.</summary>
    public static readonly Error WriteOffDraftWaiting = Error.Conflict(
        "Loan.WriteOffDraftWaiting", "A write-off entry of this loan is still waiting; post it or cancel it first.");

    public static readonly Error NotCollection = Error.Conflict("Loan.NotCollection", "The document is not a loan collection.");

    /// <summary>R2-FIX-1 (I-1, B5): an opening loan's opening figures cannot be edited, nor the loan cancelled, once a
    /// document collection or a write-off (Draft, Pending or Approved) exists.</summary>
    public static readonly Error OpeningLocked = Error.Conflict(
        "Loan.OpeningLocked", "The existing loan has collections or a write-off; its opening figures can no longer be changed or the loan cancelled.");

    /// <summary>R2-FIX-1 (I-1): the collected-so-far is at least 0 and below the net due (an ended loan is not entered).</summary>
    public static readonly Error OpeningAmountInvalid = Error.BadRequest(
        "Loan.OpeningAmountInvalid", "The amount collected so far must be at least 0 and less than the net due.");

    /// <summary>R2-FIX-1 (I-1): the as-of date is on or after the execution date.</summary>
    public static readonly Error OpeningDateInvalid = Error.BadRequest(
        "Loan.OpeningDateInvalid", "The as-of date must not be before the loan's execution date.");
}
