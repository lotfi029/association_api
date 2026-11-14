using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class SeasonErrors
{
    public static readonly Error NotFound = Error.NotFound("Season.NotFound", "Season was not found.");

    /// <summary>E3: every new kitchen document needs the kitchen's Active season.</summary>
    public static readonly Error NoActiveSeason = Error.Conflict(
        "Season.NoActiveSeason", "The kitchen has no active season; create or activate a season first.");

    public static readonly Error AlreadyActive = Error.Conflict(
        "Season.AlreadyActive", "The kitchen already has an active season.");

    public static readonly Error Closed = Error.Conflict("Season.Closed", "This season is closed.");

    public static readonly Error NotActive = Error.Conflict("Season.NotActive", "This season is not active.");

    public static readonly Error NotPlanned = Error.Conflict("Season.NotPlanned", "Only a planned season can be edited.");

    public static readonly Error InvalidDates = Error.BadRequest("Season.InvalidDates", "The end date must be on or after the start date.");

    /// <summary>SE-A3 (N2): one row per (season, supplier, role).</summary>
    public static readonly Error SponsorExists = Error.Conflict("Season.SponsorExists", "This supporter is already declared for this season in this role.");

    public static readonly Error SponsorNotFound = Error.NotFound("Season.SponsorNotFound", "The season supporter was not found.");

    /// <summary>SE-A3 (R2): the letter is for a sponsor who appears in the season report.</summary>
    public static readonly Error SponsorNotInReport = Error.NotFound("Season.SponsorNotInReport", "This supplier does not appear in the season report.");

    /// <summary>N7: the blockers travel in the problem's <c>blockers</c> member; the message is fixed text.</summary>
    public static Error CloseBlocked(IReadOnlyList<object> blockers) =>
        Error.Conflict("Season.CloseBlocked", "The season cannot be closed until every blocker is resolved.")
        with
        { Extensions = new Dictionary<string, object?> { ["blockers"] = blockers } };

    /// <summary>KV2-K10 (SE-4/5, R2): the carry-over season must be another Planned season of the same kitchen.</summary>
    public static readonly Error CarryOverInvalid = Error.Conflict(
        "Season.CarryOverInvalid", "Store stock can be carried over only to another planned season of the same kitchen.");

    /// <summary>KV2 (SE-6): a season with confirmed production can't be cancelled - close it instead.</summary>
    public static readonly Error HasProduction = Error.Conflict(
        "Season.HasProduction", "Something was produced in this season; it can't be cancelled - close it instead.");
}
