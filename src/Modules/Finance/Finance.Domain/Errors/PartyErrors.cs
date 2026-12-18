using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>PTY: party accounts, pockets and moves. Every code has an entry in both resx files.</summary>
internal static class PartyErrors
{
    public static readonly Error NotFound = Error.NotFound("Party.NotFound", "The party account was not found.");

    public static readonly Error NotSponsor = Error.Conflict("Party.NotSponsor", "Only a sponsor account has pockets to manage.");

    public static readonly Error Closed = Error.Conflict("Party.Closed", "The party account is closed.");

    public static readonly Error AssociationCannotClose = Error.Conflict(
        "Party.AssociationCannotClose", "The association's account cannot be closed.");

    public static readonly Error BalanceNotZero = Error.Conflict(
        "Party.BalanceNotZero", "The party account can be closed only at a zero balance.");

    public static readonly Error PocketInsufficient = Error.Conflict(
        "Party.PocketInsufficient", "The pocket does not hold this much.");

    public static readonly Error AssociationInsufficient = Error.Conflict(
        "Party.AssociationInsufficient", "The association's money in this fund is not enough to pay the rest.");

    public static readonly Error SamePocket = Error.BadRequest("Party.SamePocket", "Choose two different pockets.");

    public static readonly Error SponsorIsVendor = Error.Conflict("Party.SponsorIsVendor", "A vendor has no party account.");
}
