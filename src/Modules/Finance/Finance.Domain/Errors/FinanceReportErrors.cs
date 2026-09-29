using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>F8 - reports. <see cref="ExportNotPermitted"/> reuses the code string Inventory (INV-FIX-5/H6) and Kitchen (K10)
/// already declare - one resx entry for the same meaning (resx keys are not module-scoped).</summary>
internal static class FinanceReportErrors
{
    public static readonly Error ExportNotPermitted = Error.Forbidden("Report.ExportNotPermitted", "You do not hold permission to export this report.");

    public static readonly Error FormatInvalid = Error.BadRequest("Finance.ReportFormatInvalid", "The format must be json or csv.");
}
