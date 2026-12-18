using System.Globalization;
using SharedKernel;

namespace Beneficiaries.Domain.Errors;

/// <summary>SPN (the sponsorship engine, schema <c>spn</c>): every code has an Arabic and English resx entry.</summary>
internal static class SponsorErrors
{
    public static readonly Error DurationTypeNotFound = Error.NotFound("Spn.DurationTypeNotFound", "Duration type was not found.");
    public static readonly Error DurationTypeInactive = Error.Conflict("Spn.DurationTypeInactive", "The duration type is inactive.");
    public static readonly Error NameTaken = Error.Conflict("Spn.NameTaken", "The name is already used.");

    public static readonly Error NeedNotFound = Error.NotFound("Spn.NeedNotFound", "Sponsorship need was not found.");
    public static readonly Error NeedNotDraft = Error.Conflict("Spn.NeedNotDraft", "Only a draft need can be changed or submitted.");
    public static readonly Error NeedNotPending = Error.Conflict("Spn.NeedNotPending", "The need is not waiting for approval.");
    public static readonly Error NeedNotApproved = Error.Conflict("Spn.NeedNotApproved", "Only an approved need can be assigned.");
    public static readonly Error NeedClosed = Error.Conflict("Spn.NeedClosed", "The need has ended or was cancelled.");
    public static readonly Error NeedNoCost = Error.Conflict("Spn.NeedNoCost", "The need has no cost to approve.");
    public static readonly Error SelfApproval = Error.Conflict("Spn.SelfApproval", "The same person cannot propose and approve.");
    public static readonly Error ItemRequired = Error.BadRequest("Spn.ItemRequired", "A goods need needs an item, a warehouse and a quantity.");
    public static readonly Error ItemNotAllowed = Error.BadRequest("Spn.ItemNotAllowed", "A cash need takes no item.");
    public static readonly Error ItemNotFound = Error.NotFound("Spn.ItemNotFound", "The item was not found or is inactive.");
    public static readonly Error QuantityNotWhole = Error.BadRequest("Spn.QuantityNotWhole", "The item's unit takes whole numbers only.");
    public static readonly Error NoInventoryRate = Error.Conflict("Spn.NoInventoryRate", "The item has no stock price in this warehouse - enter the price by hand.");
    public static readonly Error EndBeforeDue = Error.BadRequest("Spn.EndBeforeDue", "The end date cannot be before the due date.");
    public static readonly Error OneTimeNoEnd = Error.BadRequest("Spn.OneTimeNoEnd", "A one-time need has no end date.");
    public static readonly Error FamilyNotFound = Error.NotFound("Spn.FamilyNotFound", "The family was not found.");
    public static readonly Error FamilyInactive = Error.Conflict("Spn.FamilyInactive", "The family is not active.");
    public static readonly Error BeneficiaryNotInFamily = Error.BadRequest("Spn.BeneficiaryNotInFamily", "The person is not an active member of this family.");
    public static readonly Error NeedLineNotFound = Error.NotFound("Spn.NeedLineNotFound", "The case-study need line was not found in this family.");

    public static readonly Error CostNotFound = Error.NotFound("Spn.CostNotFound", "The cost change was not found.");
    public static readonly Error CostNotProposed = Error.Conflict("Spn.CostNotProposed", "The change is not waiting for approval.");
    public static readonly Error CostBeforeLast = Error.Conflict("Spn.CostBeforeLast", "A change takes effect after the last approved one.");
    public static readonly Error CostPending = Error.Conflict("Spn.CostPending", "Another change of this need is already waiting for approval.");
    public static readonly Error CashAltGoodsOnly = Error.BadRequest("Spn.CashAltGoodsOnly", "A cash alternative is for goods needs only.");
    public static readonly Error AmountInvalid = Error.BadRequest("Spn.AmountInvalid", "The amount must be greater than zero.");

    public static readonly Error SponsorshipNotFound = Error.NotFound("Spn.SponsorshipNotFound", "Sponsorship was not found.");
    public static readonly Error SponsorshipNotDraft = Error.Conflict("Spn.SponsorshipNotDraft", "Only a draft sponsorship can be changed this way.");
    public static readonly Error SponsorshipClosed = Error.Conflict("Spn.SponsorshipClosed", "The sponsorship is closed.");
    public static readonly Error SponsorshipNotActive = Error.Conflict("Spn.SponsorshipNotActive", "The sponsorship is not active.");
    public static readonly Error DirectNeedsOneSponsor = Error.Conflict("Spn.DirectNeedsOneSponsor", "A direct sponsorship has exactly one sponsor who pays the full cost.");
    public static readonly Error BatchNeedsSponsor = Error.Conflict("Spn.BatchNeedsSponsor", "A batch needs at least one sponsor.");
    public static readonly Error ShareNotAllowed = Error.BadRequest("Spn.ShareNotAllowed", "This way of sharing does not fit the sponsorship type.");
    public static readonly Error FixedAmountRequired = Error.BadRequest("Spn.FixedAmountRequired", "A fixed-amount sponsor needs an amount and a duration type.");
    public static readonly Error MemberNotFound = Error.NotFound("Spn.MemberNotFound", "The sponsor was not found in this sponsorship.");
    public static readonly Error MemberExists = Error.Conflict("Spn.MemberExists", "This sponsor is already in the sponsorship.");
    public static readonly Error MemberEnded = Error.Conflict("Spn.MemberEnded", "This sponsor has left the sponsorship.");
    public static readonly Error MemberNotFixed = Error.Conflict("Spn.MemberNotFixed", "Only a fixed-amount sponsor has an amount.");
    public static readonly Error MemberNotResponsible = Error.Conflict("Spn.MemberNotResponsible", "Needs are assigned to a responsible sponsor only.");
    public static readonly Error SponsorNotFound = Error.NotFound("Spn.SponsorNotFound", "The sponsor was not found, is inactive, or is a vendor.");
    public static readonly Error FundNotFound = Error.NotFound("Spn.FundNotFound", "The fund was not found or is inactive.");
    public static readonly Error HasOpenOrders = Error.Conflict("Spn.HasOpenOrders", "The sponsorship has orders that are not completed or cancelled.");
    public static readonly Error ReasonRequired = Error.BadRequest("Spn.ReasonRequired", "A reason is required.");

    public static readonly Error AssignmentNotFound = Error.NotFound("Spn.AssignmentNotFound", "The assignment was not found.");
    public static readonly Error NeedAlreadyAssigned = Error.Conflict("Spn.NeedAlreadyAssigned", "The need is already assigned to a sponsorship.");
    public static readonly Error TargetReached = Error.Conflict("Spn.TargetReached", "The sponsorship has reached its target number of families.");
    public static readonly Error AssignmentEnded = Error.Conflict("Spn.AssignmentEnded", "The assignment has already ended.");
    public static readonly Error DateBeforeStart = Error.BadRequest("Spn.DateBeforeStart", "The date is before the start.");

    public static readonly Error PaymentNotFound = Error.NotFound("Spn.PaymentNotFound", "The payment was not found.");
    public static readonly Error PaymentNotPending = Error.Conflict("Spn.PaymentNotPending", "The payment is not waiting for approval.");
    public static readonly Error FutureDate = Error.BadRequest("Spn.FutureDate", "The date cannot be after today.");
    public static readonly Error DateInPast = Error.BadRequest("Spn.DateInPast", "The date cannot be before today: what already happened stays as it was.");

    public static readonly Error OrderNotFound = Error.NotFound("Spn.OrderNotFound", "The disbursement order was not found.");
    public static readonly Error OrderNotPrepared = Error.Conflict("Spn.OrderNotPrepared", "The order is not waiting for approval.");
    public static readonly Error OrderNotApproved = Error.Conflict("Spn.OrderNotApproved", "Only an approved order can be executed.");
    public static readonly Error OrderNotExecuted = Error.Conflict("Spn.OrderNotExecuted", "Delivery is confirmed after the order is executed.");
    public static readonly Error OrderCannotCancel = Error.Conflict("Spn.OrderCannotCancel", "An executed order cannot be cancelled.");
    public static readonly Error OrderEmpty = Error.BadRequest("Spn.OrderEmpty", "Pick at least one due row.");
    public static readonly Error OrderTooLarge = Error.BadRequest("Spn.OrderTooLarge", "An order holds at most 500 rows.");
    public static readonly Error OrderMixedKinds = Error.BadRequest("Spn.OrderMixedKinds", "An order is all cash or all goods.");
    public static readonly Error DueNotFound = Error.NotFound("Spn.DueNotFound", "A picked due row was not found or is not due.");
    public static readonly Error DueTaken = Error.Conflict("Spn.DueTaken", "A picked row is already on another order.");
    public static readonly Error LineHeld = Error.Conflict("Spn.LineHeld", "Some rows are held: their sponsor has not paid and the pool cannot cover them.");
    public static readonly Error FundInsufficient = Error.Conflict("Spn.FundInsufficient", "The fund balance does not cover the order total.");
    // PTY rule 10: the engine refuses new money out of an inactive sponsor or a closed party account (Finance's codes; one resx key).
    public static readonly Error SponsorInactive = Error.Conflict("Party.Inactive", "The sponsor is inactive: no new money moves for him.");
    public static readonly Error SponsorAccountClosed = Error.Conflict("Party.AccountClosed", "The sponsor's party account is closed.");
    public static readonly Error ChargeReasonRequired = Error.BadRequest("Spn.ChargeReasonRequired", "A reason is required when the association pays the rest of the order.");

    public static readonly Error ChargeChoiceInvalid = Error.BadRequest("Spn.ChargeChoiceInvalid", "The choice must be Own or AssociationPaysRest.");

    /// <summary>PTY decision 14: posting at once (an account picked) needs Finance.Transactions.Submit; without it the
    /// action still finishes and Finance gets a Draft.</summary>
    public static readonly Error PostNotPermitted = Error.Forbidden(
        "Spn.PostNotPermitted", "Posting the money document at once needs Finance.Transactions.Submit.");

    public static readonly Error ChargeAssociationNotPermitted = Error.Forbidden(
        "Spn.ChargeAssociationNotPermitted", "Paying the rest from the association's money needs Beneficiaries.SponsorOrders.ChargeAssociation.");

    /// <summary>PTY decision 12: the association's money in the order's fund does not cover the rest. Args = the rest, the money found.</summary>
    public static Error AssociationInsufficient(decimal rest, decimal available) =>
        Error.Conflict("Party.AssociationInsufficient", "The association's money in this fund does not cover the rest: {0} needed ({1} available).") with { Args = [rest.ToString("0.00", CultureInfo.InvariantCulture), available.ToString("0.00", CultureInfo.InvariantCulture)] };

    /// <summary>PTY: the sponsors' money in the order's fund (posted in Finance, net of orders still waiting there, within the
    /// pocket spending caps) does not cover the order. Args = the shortfall, the money found.</summary>
    public static Error PocketsInsufficient(decimal shortfall, decimal available) =>
        Error.Conflict("Spn.PocketsInsufficient", "The sponsors' money does not cover the order: {0} short ({1} available).") with { Args = [shortfall.ToString("0.00", CultureInfo.InvariantCulture), available.ToString("0.00", CultureInfo.InvariantCulture)] };
    public static readonly Error LineNotFound = Error.NotFound("Spn.LineNotFound", "The order line was not found.");
    public static readonly Error LineConfirmed = Error.Conflict("Spn.LineConfirmed", "Delivery of this line is already confirmed.");
    public static readonly Error ProofRequired = Error.BadRequest("Spn.ProofRequired", "Delivery needs a proof file (image or PDF).");
    public static readonly Error NoteRequired = Error.BadRequest("Spn.NoteRequired", "Say why the family did not receive it.");
    public static readonly Error IssueNotSubmitted = Error.Conflict("Spn.IssueNotSubmitted", "The stock issue for this line is not submitted yet.");

    public static readonly Error RangeInvalid = Error.BadRequest("Spn.RangeInvalid", "The date range is not valid (at most 2 years).");
    public static readonly Error FormatInvalid = Error.BadRequest("Spn.FormatInvalid", "The format must be xlsx, pdf, docx or csv.");
    public static readonly Error ExportNotPermitted = Error.Forbidden("Report.ExportNotPermitted", "You do not hold permission to export this report.");
    public static readonly Error FamilyHasSponsorNeeds = Error.Conflict("Spn.FamilyHasSponsorNeeds", "The family has sponsorship needs.");
    public static readonly Error FamilyHasLiveAssignments = Error.Conflict("Spn.FamilyHasLiveAssignments", "The family has needs assigned to a sponsorship - end them first.");

    // SPN-R: a need for a sponsor.
    public static readonly Error RecipientRequired = Error.BadRequest("Spn.RecipientRequired", "Choose who the need is for: a family or a sponsor, not both.");
    public static readonly Error RecipientSupplierNotFound = Error.NotFound("Spn.RecipientSupplierNotFound", "The sponsor the need is for was not found.");
    public static readonly Error RecipientSupplierInactive = Error.Conflict("Spn.RecipientSupplierInactive", "The sponsor the need is for is inactive.");
    public static readonly Error RecipientSupplierVendor = Error.Conflict("Spn.RecipientSupplierVendor", "A need can't be for a vendor - only for a donor or sponsor.");
    public static readonly Error SelfSponsorship = Error.Conflict("Spn.SelfSponsorship", "A sponsor can't sponsor a need that is for himself.");
    public static readonly Error SponsorRecipientNoPerson = Error.BadRequest("Spn.SponsorRecipientNoPerson", "A need for a sponsor has no person and no need line.");
}
