using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>F8 - reports. <see cref="ExportNotPermitted"/> reuses the code string Inventory (INV-FIX-5/H6) and Kitchen (K10)
/// already declare - one resx entry for the same meaning (resx keys are not module-scoped).</summary>
internal static class FinanceReportErrors
{
    public static readonly Error ExportNotPermitted = Error.Forbidden("Report.ExportNotPermitted", "You do not hold permission to export this report.");

    public static readonly Error FormatInvalid = Error.BadRequest("Finance.ReportFormatInvalid", "The format must be json or csv.");

    /// <summary>BS-A9: the sponsorship dashboard and reports - the start date is after the end date.</summary>
    public static readonly Error RangeInvalid = Error.BadRequest("Finance.ReportRangeInvalid", "The start date must be on or before the end date.");

    /// <summary>BS-A9 (P4): the sponsorship dashboard and R-S1 accept at most 120 months (one cap for both).</summary>
    public static readonly Error RangeTooLong = Error.BadRequest("Finance.ReportRangeTooLong", "The range may cover at most 120 months.");

    /// <summary>BS-A9 (N3): R-S2's month must lie between the earliest sponsorship start and the current month + 12.</summary>
    public static readonly Error MonthOutOfRange = Error.BadRequest("Finance.ReportMonthOutOfRange", "The month is outside the sponsorships' months.");
}
