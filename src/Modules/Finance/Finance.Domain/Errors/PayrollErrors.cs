using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>Rev. 2 §3.6: payroll posting «ترحيل الرواتب». Every code has an entry in both resx files.</summary>
internal static class PayrollErrors
{
    public static readonly Error NotFound = Error.NotFound("Payroll.NotFound", "The payroll month was not found.");

    /// <summary>One live (Draft or Posted) sheet per month; reverse it first.</summary>
    public static readonly Error MonthAlreadyPosted = Error.Conflict("Payroll.MonthAlreadyPosted", "This month's payroll already exists; reverse it first.");

    public static readonly Error NotDraft = Error.Conflict("Payroll.NotDraft", "Only a Draft payroll month can be changed or posted.");

    public static readonly Error NotPosted = Error.Conflict("Payroll.NotPosted", "Only a posted payroll month can be reversed.");

    /// <summary>R2: a net-pay document is Approved and not reversed by an approved reversal.</summary>
    public static readonly Error HasApprovedPayments = Error.Conflict(
        "Payroll.HasApprovedPayments", "A net-pay payment is already approved; reverse it first.");

    /// <summary>A1: every fund of the lines needs exactly one active account of that fund; the funds are in
    /// <c>Extensions.funds</c>.</summary>
    public static readonly Error AccountFundMismatch = Error.Conflict(
        "Payroll.AccountFundMismatch", "Choose exactly one active account of each fund in the sheet.");

    public static readonly Error NothingToPost = Error.Conflict("Payroll.NothingToPost", "The sheet has no net pay to post.");

    public static readonly Error LineNotFound = Error.NotFound("Payroll.LineNotFound", "A department in the list is not on this sheet.");
}
