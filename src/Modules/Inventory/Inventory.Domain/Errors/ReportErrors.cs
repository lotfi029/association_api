using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class ReportErrors
{
    /// <summary>INV-FIX-5/H6. N9's own doc comment on <c>ReportEndpoints</c> called
    /// <c>Inventory.Reports.Export</c> "a frontend-only gate... never referenced server-side" - a
    /// deliberate decision at the time, reversed here by the implementation review: a caller who
    /// can reach <c>Reports.View</c> but not <c>Reports.Export</c> must not be able to pull the
    /// larger export-sized page just by setting <c>export=true</c> on the request.</summary>
    public static readonly Error ExportNotPermitted = Error.Forbidden(
        "Report.ExportNotPermitted", "You do not hold permission to export this report.");
}
