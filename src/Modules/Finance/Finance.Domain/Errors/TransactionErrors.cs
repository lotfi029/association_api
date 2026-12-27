using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>Money documents: the workflow, the submit/approve rules, reversal, the dimensions and the attachment. Every
/// code has an entry in both resx files.</summary>
internal static class TransactionErrors
{
    public static readonly Error NotFound = Error.NotFound("Finance.TransactionNotFound", "The transaction was not found.");

    /// <summary>The register's search matched more names than one search takes: refused, never answered with a part of the rows.</summary>
    public static readonly Error SearchTooBroad = Error.BadRequest(
        "Finance.SearchTooBroad", "The search text matches too many names. Type more letters.");

    /// <summary>R2: re-checked after the document lock - the document is not in the status this action needs.</summary>
    public static readonly Error InvalidTransition = Error.Conflict(
        "Finance.InvalidTransition", "The transaction is not in a status that allows this action.");

    /// <summary>FR-49: only a Draft can be edited or have its attachment changed.</summary>
    public static readonly Error NotEditable = Error.Conflict("Finance.NotEditable", "Only a draft can be edited.");

    /// <summary>INT-1: a sponsorship's payment or cash order keeps the amount the sponsorship set.</summary>
    public static readonly Error SponsorshipDocumentLocked = Error.Conflict(
        "Finance.SponsorshipDocumentLocked", "This document records a sponsorship payment or order: its amount and fund come from the sponsorship.");

    /// <summary>PTY decision 14: a sponsorship document flagged for review (a capped amount, an inactive fund or category)
    /// is never posted at once - the accountant reviews it in Finance.</summary>
    public static readonly Error SponsorshipNeedsReview = Error.Conflict(
        "Finance.SponsorshipNeedsReview", "This sponsorship document needs review in Finance before it can be posted.");

    /// <summary>KOC: an expense paying a kitchen «تكلفة أخرى» keeps the kitchen's amount: it is changed in the kitchen.</summary>
    public static readonly Error KitchenCostLocked = Error.Conflict(
        "Finance.KitchenCostLocked", "This expense pays a kitchen cost: its amount is changed in the kitchen.");

    /// <summary>O3: only when <c>Finance.RequireDifferentApprover</c> is true.</summary>
    public static readonly Error SelfApproval = Error.Conflict("Finance.SelfApproval", "The creator cannot approve their own transaction.");

    /// <summary>D-FIN-18: an approved reconciliation locks the account on and before its date.</summary>
    public static readonly Error PeriodReconciled = Error.Conflict(
        "Finance.PeriodReconciled", "The date falls in a reconciled period of this account.");

    public static readonly Error AlreadyReversed = Error.Conflict("Finance.AlreadyReversed", "The transaction is already reversed or has a reversal in progress.");

    public static readonly Error CannotReverseReversal = Error.Conflict("Finance.CannotReverseReversal", "A reversal cannot be reversed.");

    /// <summary>«عكس» in one step also posts, so Finance.Transactions.Reverse alone is not enough.</summary>
    public static readonly Error SubmitRequired = Error.Forbidden(
        "Finance.SubmitRequired", "Reversing and posting in one step needs the permission to post transactions.");

    /// <summary>A loan collection's review stays with the loans route and <c>Finance.Loans.Manage</c>.</summary>
    public static readonly Error ReviewLoanCollection = Error.Conflict(
        "Finance.ReviewLoanCollection", "A loan collection is reviewed from the loans page.");

    /// <summary>Only a posted document is marked as reviewed; a draft is finished or cancelled.</summary>
    public static readonly Error ReviewNotPosted = Error.Conflict(
        "Finance.ReviewNotPosted", "Only a posted transaction can be marked as reviewed. Post or cancel the draft instead.");

    /// <summary>D-FIN-14: a transfer between an account and itself.</summary>
    public static readonly Error SameAccount = Error.BadRequest("Finance.SameAccount", "A transfer needs two different accounts.");

    /// <summary>A «تحويل بين الصناديق» from a fund to itself.</summary>
    public static readonly Error SameFund = Error.BadRequest("Finance.SameFund", "A transfer between funds needs two different funds.");

    /// <summary>The general fund's part of a payment goes back with the payment, never alone.</summary>
    public static readonly Error FundTransferLinked = Error.Conflict(
        "Finance.FundTransferLinked", "This transfer completes a payment and is reversed together with it.");

    /// <summary>The payment took its rest from the general fund, so undoing it moves that fund's money too.</summary>
    public static readonly Error ReverseNeedsGeneralFund = Error.Forbidden(
        "Finance.ReverseNeedsGeneralFund", "The general fund paid part of this document. Someone who works in the general fund can reverse it.");

    /// <summary>A system-generated draft is cancelled by a non-creator only with a reason (plan §2 Cancel).</summary>
    public static readonly Error ReasonRequired = Error.BadRequest("Finance.ReasonRequired", "A reason is required.");

    public static readonly Error NotCreator = Error.Forbidden(
        "Finance.NotCreator", "Only the creator (or an approver) can change or cancel this transaction.");

    // ---------------- changing the fund of a waiting document ----------------
    public static readonly Error FundFixedLoan = Error.Conflict("Finance.FundFixedLoan", "A loan's document stays on the loan fund.");

    public static readonly Error FundFixedSponsorship = Error.Conflict("Finance.FundFixedSponsorship", "A sponsorship's document stays on the sponsorship's fund.");

    public static readonly Error FundFixedSettlement = Error.Conflict("Finance.FundFixedSettlement", "A settlement stays on the fund of the open amount it settles.");

    public static readonly Error FundFixedTransfer = Error.Conflict("Finance.FundFixedTransfer", "A transfer between funds keeps its two funds; edit it to change them.");

    public static readonly Error FundFixedCorrection = Error.Conflict("Finance.FundFixedCorrection", "A reversal or a count difference stays on its own fund.");

    public static readonly Error FundUnchanged = Error.Conflict("Finance.FundUnchanged", "The document is already on this fund.");

    public static readonly Error AccountRequired = Error.Conflict("Finance.AccountRequired", "Choose the account first.");

    public static readonly Error FundRequired = Error.Conflict("Finance.FundRequired", "Choose the fund first.");

    public static readonly Error CategoryRequired = Error.Conflict("Finance.CategoryRequired", "Choose the category before submitting.");

    /// <summary>D-FIN-20: a system draft at 0 («بلا سعر») cannot be submitted until an amount is set.</summary>
    public static readonly Error AmountRequired = Error.Conflict("Finance.AmountRequired", "Set the amount before submitting.");

    public static readonly Error CategoryMismatch = Error.Conflict(
        "Finance.CategoryMismatch", "The category does not match the transaction's direction or its fund.");

    public static readonly Error CategoryReserved = Error.Conflict(
        "Finance.CategoryReserved", "This category is reserved for sponsorship payments or reconciliation adjustments.");

    /// <summary>D-FIN-22.</summary>
    public static readonly Error PaymentMethodMismatch = Error.Conflict(
        "Finance.PaymentMethodMismatch", "The payment method does not match the account type (cash needs a cash account; transfer, cheque and card need a bank account).");

    public static readonly Error PaymentMethodInvalid = Error.BadRequest(
        "Finance.PaymentMethodInvalid", "The payment method must be Cash, BankTransfer, Cheque, Card or MobileWallet.");

    /// <summary>Plan §2 "Kitchen dimension".</summary>
    public static readonly Error KitchenOnlyOnKitchenFund = Error.BadRequest(
        "Finance.KitchenOnlyOnKitchenFund", "A kitchen or a season can only be set on a Kitchen-fund transaction.");

    public static readonly Error KitchenNotFound = Error.NotFound("Finance.KitchenNotFound", "The kitchen was not found.");

    public static readonly Error SeasonNotFound = Error.NotFound("Finance.SeasonNotFound", "The season was not found.");

    public static readonly Error SeasonNotOfKitchen = Error.Conflict("Finance.SeasonNotOfKitchen", "The season does not belong to the kitchen.");

    public static readonly Error SupplierNotFound = Error.NotFound("Finance.SupplierNotFound", "The supplier was not found.");

    public static readonly Error BeneficiaryNotFound = Error.NotFound("Finance.BeneficiaryNotFound", "The beneficiary was not found.");

    /// <summary>BS-A4: an expense's payee beneficiary, and a borrower's linked beneficiary, must be active.</summary>
    public static readonly Error BeneficiaryInactive = Error.Conflict("Finance.BeneficiaryInactive", "The beneficiary is inactive.");

    // ---------------- attachment (D-FIN-23) ----------------
    public static readonly Error AttachmentNotFound = Error.NotFound("Finance.AttachmentNotFound", "The transaction has no attachment.");

    public static readonly Error AttachmentEmpty = Error.BadRequest("Finance.AttachmentEmpty", "The uploaded file is empty.");

    public static readonly Error AttachmentExtension = Error.BadRequest("Finance.AttachmentExtension", "This file type is not allowed.");

    public static readonly Error AttachmentTooLarge = Error.BadRequest("Finance.AttachmentTooLarge", "The file exceeds the maximum size.");

    public static readonly Error AttachmentContentMismatch = Error.BadRequest(
        "Finance.AttachmentContentMismatch", "The file's content does not match its extension.");
}
