using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>Sponsorships (kafala): the sponsor and beneficiary checks, the workflow, payments and credit (O4/R7). Every code
/// has an entry in both resx files.</summary>
internal static class SponsorshipErrors
{
    public static readonly Error NotFound = Error.NotFound("Sponsorship.NotFound", "The sponsorship was not found.");

    /// <summary>D-FIN-2: a sponsor is a donor supplier - never a vendor.</summary>
    public static readonly Error SponsorNotDonor = Error.Conflict("Sponsorship.SponsorNotDonor", "The sponsor must be a donor, not a vendor.");

    public static readonly Error SponsorInactive = Error.Conflict("Sponsorship.SponsorInactive", "The sponsor is inactive.");

    public static readonly Error BeneficiaryInactive = Error.Conflict("Sponsorship.BeneficiaryInactive", "The beneficiary is inactive.");

    public static readonly Error InvalidTransition = Error.Conflict(
        "Sponsorship.InvalidTransition", "The sponsorship is not in a status that allows this action.");

    /// <summary>O4, policy Reject: more than the remaining total (minus credit and pending payments).</summary>
    public static readonly Error Overpaid = Error.Conflict("Sponsorship.Overpaid", "The payment is more than the sponsorship's remaining total.");

    public static readonly Error HasPendingPayments = Error.Conflict(
        "Sponsorship.HasPendingPayments", "The sponsorship has a payment waiting for approval.");

    /// <summary>R7 default: complete is refused while credit remains unless the remaining installments are waived explicitly.</summary>
    public static readonly Error HasCredit = Error.Conflict(
        "Sponsorship.HasCredit", "The sponsorship still has credit; confirm waiving the remaining installments to complete it.");

    public static readonly Error HasUnpaid = Error.Conflict(
        "Sponsorship.HasUnpaid", "The sponsorship still has unpaid installments; confirm waiving them to complete it.");

    public static readonly Error TooManyInstallments = Error.BadRequest(
        "Sponsorship.TooManyInstallments", "The schedule would have more than 600 installments.");

    public static readonly Error AccountFundMismatch = Error.Conflict(
        "Sponsorship.AccountFundMismatch", "The payment account must belong to the sponsorship's fund.");

    public static readonly Error PaidBeyondEnd = Error.Conflict(
        "Sponsorship.PaidBeyondEnd", "An installment after the new end date is already paid.");

    public static readonly Error EffectiveDateInvalid = Error.BadRequest(
        "Sponsorship.EffectiveDateInvalid", "The effective date must be within the sponsorship's dates.");
}
