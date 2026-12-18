using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>PTY: party accounts, pockets and moves. Every code has an entry in both resx files.</summary>
internal static class PartyErrors
{
    public static readonly Error NotFound = Error.NotFound("Party.NotFound", "The party account was not found.");

    public static readonly Error NotSponsor = Error.Conflict("Party.NotSponsor", "Only a sponsor account has pockets to manage.");

    public static readonly Error AccountClosed = Error.Conflict("Party.AccountClosed", "The party account is closed.");

    public static readonly Error AssociationCannotClose = Error.Conflict(
        "Party.AssociationCannotClose", "The association's account cannot be closed.");

    public static readonly Error NotZero = Error.Conflict(
        "Party.NotZero", "The party account can be closed only when every pocket is zero.");

    public static readonly Error PocketInsufficient = Error.Conflict(
        "Party.PocketInsufficient", "The pocket does not hold this much.");

    public static readonly Error AssociationInsufficient = Error.Conflict(
        "Party.AssociationInsufficient", "The association's money in this fund is not enough to pay the rest.");

    public static readonly Error MoveSamePocket = Error.BadRequest("Party.MoveSamePocket", "Choose two different pockets.");

    public static readonly Error MoveOtherParty = Error.BadRequest(
        "Party.MoveOtherParty", "A move stays inside one sponsor's own pockets.");

    public static readonly Error MoveFundMismatch = Error.BadRequest(
        "Party.MoveFundMismatch", "The sponsorship's pocket is in another fund.");

    public static readonly Error Inactive = Error.Conflict("Party.Inactive", "The party is inactive; no new movement is allowed.");

    public static readonly Error FreeFundNotEmpty = Error.Conflict(
        "Party.FreeFundNotEmpty", "The free pocket's fund changes only while the free pocket is zero.");

    public static readonly Error HasMovement = Error.Conflict("Party.HasMovement", "The party has movement in its party account.");

    public static readonly Error SponsorIsVendor = Error.Conflict("Party.SponsorIsVendor", "A vendor has no party account.");
}
