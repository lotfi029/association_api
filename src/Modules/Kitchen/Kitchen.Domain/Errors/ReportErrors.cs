using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class ReportErrors
{
    public static readonly Error ExportNotPermitted = Error.Forbidden(
        "Report.ExportNotPermitted", "You do not hold permission to export reports.");
}
