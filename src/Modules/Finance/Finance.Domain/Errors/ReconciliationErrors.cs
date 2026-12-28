using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>F7 - reconciliation (plan §2, FR-38..40, O3, O7, O8, N4). Every code has an entry in both resx files.</summary>
internal static class ReconciliationErrors
{
    public static readonly Error NotFound = Error.NotFound("Reconciliation.NotFound", "The reconciliation was not found.");

    /// <summary>association_docs#216: an account holds every fund's money, so whoever checks it works in all of them.</summary>
    public static readonly Error NeedsAllFunds = Error.Forbidden(
        "Reconciliation.NeedsAllFunds", "Counting a box or checking a bank account needs access to all the funds.");

    public static readonly Error InvalidTransition = Error.Conflict(
        "Reconciliation.InvalidTransition", "The reconciliation is not in a state that allows this action.");

    public static readonly Error KindInvalid = Error.BadRequest("Reconciliation.KindInvalid", "The kind must be CashCount or BankStatement.");

    public static readonly Error KindMismatch = Error.Conflict(
        "Reconciliation.KindMismatch", "A cash count is for a cash account and a bank statement for a bank account.");

    public static readonly Error WrongKind = Error.Conflict("Reconciliation.WrongKind", "This step does not apply to this kind of reconciliation.");

    public static readonly Error AsOfInFuture = Error.BadRequest("Reconciliation.AsOfInFuture", "The as-of date cannot be later than today.");

    public static readonly Error BeforeLastReconciled = Error.Conflict(
        "Reconciliation.BeforeLastReconciled", "The as-of date must be after the account's last approved reconciliation.");

    public static readonly Error OpenExists = Error.Conflict("Reconciliation.OpenExists", "The account already has an open reconciliation.");

    public static readonly Error DenominationUnknown = Error.BadRequest(
        "Reconciliation.DenominationUnknown", "A denomination is not in the configured list.");

    public static readonly Error ItemAlreadyCleared = Error.Conflict(
        "Reconciliation.ItemAlreadyCleared", "A ledger row was already cleared by another reconciliation.");

    public static readonly Error ItemNotCandidate = Error.Conflict(
        "Reconciliation.ItemNotCandidate", "A ledger row is not a movement of this account on or before the as-of date.");

    public static readonly Error CountRequired = Error.Conflict("Reconciliation.CountRequired", "Enter the cash count before submitting.");

    public static readonly Error StatementRequired = Error.Conflict(
        "Reconciliation.StatementRequired", "Enter the statement balance before submitting.");

    public static readonly Error ReasonRequired = Error.BadRequest(
        "Reconciliation.ReasonRequired", "A reason is required when the difference is not zero.");

    public static readonly Error SelfApproval = Error.Conflict(
        "Reconciliation.SelfApproval", "The person who prepared the reconciliation cannot approve it.");

    public static readonly Error SnapshotChanged = Error.Conflict(
        "Reconciliation.SnapshotChanged", "The account's movements changed since submit; return it to draft and submit it again.");
}
