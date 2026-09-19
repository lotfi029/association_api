using SharedKernel;

namespace Hr.Domain.Errors;

internal static class LeaveErrors
{
    public static readonly Error NotFound = Error.NotFound("Leave.NotFound", "Leave request was not found.");

    public static Error RangeInvalid(DateOnly startDate, DateOnly endDate) => Error.BadRequest(
        "Leave.RangeInvalid", $"End date {endDate} must not be before start date {startDate}.");

    public static readonly Error HalfDayInvalid =
        Error.BadRequest("Leave.HalfDayInvalid", "Not a valid half-day value.");

    public static readonly Error HalfDayRequiresSingleDay = Error.BadRequest(
        "Leave.HalfDayRequiresSingleDay", "A half-day leave must have the same start and end date.");

    public static readonly Error HalfDayNotAllowed =
        Error.BadRequest("Leave.HalfDayNotAllowed", "This leave type does not allow half-day requests.");

    public static readonly Error ZeroDays = Error.BadRequest(
        "Leave.ZeroDays", "This leave covers no working days and cannot be requested.");

    public static readonly Error NotPending = Error.Conflict("Leave.NotPending", "Only a Pending leave can be approved or rejected.");

    public static readonly Error RejectReasonRequired =
        Error.BadRequest("Leave.RejectReasonRequired", "A rejection reason is required.");

    public static readonly Error CannotCancel =
        Error.Conflict("Leave.CannotCancel", "Only a Pending or Approved leave can be cancelled.");

    public static readonly Error Overlap =
        Error.Conflict("Leave.Overlap", "This leave overlaps another Pending or Approved leave for this employee.");

    public static readonly Error BalanceExceeded = Error.Conflict(
        "Leave.BalanceExceeded", "This request exceeds the employee's remaining balance for this leave type.");

    public static readonly Error EntitledDaysInvalid = Error.BadRequest(
        "Leave.EntitledDaysInvalid", "A leave balance row requires a positive entitlement.");

    public static readonly Error SelfApprovalNotAllowed =
        Error.Conflict("Leave.SelfApprovalNotAllowed", "You cannot approve or reject your own leave request.");

    public static readonly Error AlreadyStarted = Error.Conflict(
        "Leave.AlreadyStarted", "An approved leave that has already started cannot be cancelled.");

    /// <summary>H15: ported from the source's real `RequestLeaveHandler` - `HR.Leaves.Request` can
    /// only name the caller themself; nothing else in the stack stops it, this check is the only
    /// thing that does (matches the source's own explicit comment on this point).</summary>
    public static readonly Error RequestOwnOnly =
        Error.Forbidden("Leave.RequestOwnOnly", "You can only request leave for yourself.");
}
