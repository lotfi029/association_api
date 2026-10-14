using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class ReportErrors
{
    public static readonly Error ExportNotPermitted = Error.Forbidden(
        "Report.ExportNotPermitted", "You do not hold permission to export reports.");

    /// <summary>SE-A3 (F9): recomputing a frozen season report (<c>?live=true</c>) is for the administrator only.</summary>
    public static readonly Error LiveNotPermitted = Error.Forbidden(
        "Report.LiveNotPermitted", "Only the administrator can recompute a frozen season report.");

    /// <summary>SE-A3 (F8): the CSV export names one section of the production report.</summary>
    public static readonly Error UnknownSection = Error.BadRequest(
        "Report.UnknownSection", "Unknown report section.");

    /// <summary>KX: the extras report answers JSON or, with <c>format=csv</c>, CSV - nothing else.</summary>
    public static readonly Error FormatInvalid = Error.BadRequest(
        "Report.FormatInvalid", "The format must be json or csv.");
}
