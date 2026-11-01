using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>Sponsorships (kafala): the sponsor and beneficiary checks, the workflow and payments (BS-A5: the overpayment and credit codes are gone). Every code
/// has an entry in both resx files.</summary>
internal static class SponsorshipErrors
{
    public static readonly Error NotFound = Error.NotFound("Sponsorship.NotFound", "The sponsorship was not found.");

    /// <summary>D-FIN-2: a sponsor is a donor supplier - never a vendor.</summary>
    public static readonly Error SponsorNotDonor = Error.Conflict("Sponsorship.SponsorNotDonor", "The sponsor must be a donor, not a vendor.");

    public static readonly Error SponsorInactive = Error.Conflict("Sponsorship.SponsorInactive", "The sponsor is inactive.");

    public static readonly Error BeneficiaryInactive = Error.Conflict("Sponsorship.BeneficiaryInactive", "The beneficiary is inactive.");

    // FAM-A3 (plan §6): the named member must be a member of the sponsorship's family, and Active.
    public static readonly Error MemberNotInFamily = Error.Conflict(
        "Sponsorship.MemberNotInFamily", "The chosen member is not a member of the sponsored family.");
    public static readonly Error MemberInactive = Error.Conflict(
        "Sponsorship.MemberInactive", "The chosen member is not active in the family (deceased or left).");

    public static readonly Error InvalidTransition = Error.Conflict(
        "Sponsorship.InvalidTransition", "The sponsorship is not in a status that allows this action.");

    public static readonly Error HasPendingPayments = Error.Conflict(
        "Sponsorship.HasPendingPayments", "The sponsorship has a payment waiting for approval.");

    public static readonly Error HasUnpaid = Error.Conflict(
        "Sponsorship.HasUnpaid", "The sponsorship still has unpaid installments; confirm waiving them to complete it.");

    public static readonly Error TooManyInstallments = Error.BadRequest(
        "Sponsorship.TooManyInstallments", "The schedule would have more than 600 installments.");

    public static readonly Error AccountFundMismatch = Error.Conflict(
        "Sponsorship.AccountFundMismatch", "The payment account must belong to the sponsorship's fund.");

    public static readonly Error EffectiveDateInvalid = Error.BadRequest(
        "Sponsorship.EffectiveDateInvalid", "The effective date must be within the sponsorship's dates.");
}
