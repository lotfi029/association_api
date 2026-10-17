using SharedKernel;

namespace Hr.Domain.Errors;

/// <summary>LEAVE-2: rebuilt for the three-kind leave domain (annual/unpaid vacation, hourly
/// permission). Carries over every code from the deleted leave-type/working-day domain that the
/// new state machine still needs verbatim (<see cref="NotFound"/> through
/// <see cref="CancelApprovedOnly"/>); the rest are new, for validation rules that did not exist
/// before (C5's hourly caps, the annual-balance "submit as unpaid instead" message) or that moved
/// here from <c>OverrideBalance</c>'s error set when that command was renamed to
/// <c>SetEntitlement</c>.</summary>
internal static class LeaveErrors
{
    public static readonly Error NotFound = Error.NotFound("Leave.NotFound", "Leave request was not found.");

    public static Error RangeInvalid(DateOnly startDate, DateOnly endDate) => Error.BadRequest(
        "Leave.RangeInvalid",
        $"End date {endDate.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)} must not be before start date {startDate.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}."); // BS-A6

    public static readonly Error NotPending = Error.Conflict("Leave.NotPending", "Only a Pending leave can be approved or rejected.");

    public static readonly Error RejectReasonRequired =
        Error.BadRequest("Leave.RejectReasonRequired", "A rejection reason is required.");

    public static readonly Error CannotCancel =
        Error.Conflict("Leave.CannotCancel", "Only a Pending or Approved leave can be cancelled.");

    public static readonly Error Overlap =
        Error.Conflict("Leave.Overlap", "This request overlaps another Pending or Approved request for this employee.");

    public static readonly Error SelfApprovalNotAllowed =
        Error.Conflict("Leave.SelfApprovalNotAllowed", "You cannot approve or reject your own leave request.");

    public static readonly Error AlreadyStarted = Error.Conflict(
        "Leave.AlreadyStarted", "An approved request that has already started cannot be cancelled.");

    /// <summary>Matches the source's real `RequestLeaveHandler`: `HR.Leaves.Request` can only
    /// name the caller themself - nothing else in the stack stops it, this check is the only
    /// thing that does.</summary>
    public static readonly Error RequestOwnOnly =
        Error.Forbidden("Leave.RequestOwnOnly", "You can only request leave for yourself.");

    public static readonly Error CancelOwnPendingOnly = Error.Conflict(
        "Leave.CancelOwnPendingOnly", "Only a Pending request of your own may be cancelled this way.");

    public static readonly Error CancelApprovedOnly = Error.Conflict(
        "Leave.CancelApprovedOnly", "Only an Approved request may be cancelled on someone else's behalf.");

    // C5 - hourly permission validation.

    public static readonly Error HourlySameDayRequired = Error.BadRequest(
        "Leave.HourlySameDayRequired", "An hourly permission must start and end on the same day.");

    public static readonly Error HourlyTimesRequired =
        Error.BadRequest("Leave.HourlyTimesRequired", "Start and end time are required for an hourly permission.");

    public static readonly Error HourlyTimesNotAllowed =
        Error.BadRequest("Leave.HourlyTimesNotAllowed", "Start and end time only apply to an hourly permission.");

    public static readonly Error HourlyEndAfterStartRequired =
        Error.BadRequest("Leave.HourlyEndAfterStartRequired", "End time must be after start time.");

    public static Error MaxHoursPerRequestExceeded(decimal hours, decimal max) => Error.Conflict(
        "Leave.MaxHoursPerRequestExceeded", $"This request is {hours} hours; the maximum per request is {max}.");

    public static Error MaxHoursPerMonthExceeded(decimal usedThisMonth, decimal hours, decimal max) => Error.Conflict(
        "Leave.MaxHoursPerMonthExceeded",
        $"{usedThisMonth} hours already used this month; this {hours}-hour request would exceed the {max}-hour monthly cap.");

    // C5 - annual vacation validation.

    /// <summary>The one error the prototype's own validation panel names by its exact wording
    /// ("...يمكنك تقديمه كإجازة بدون أجر") - a distinct code, not <c>Leave.RangeInvalid</c> or a
    /// generic conflict, specifically so the client can show "submit as unpaid instead" rather
    /// than a bare rejection.</summary>
    public static Error AnnualBalanceExceeded(decimal days, decimal remaining) => Error.Conflict(
        "Leave.AnnualBalanceExceeded",
        $"This request is {days} days and only {remaining} days remain - submit it as unpaid leave instead.");

    // C1/C7 - entitlement override (renamed from HR.Leaves.OverrideBalance to .SetEntitlement, C8).

    public static readonly Error EntitlementReasonRequired =
        Error.BadRequest("Leave.EntitlementReasonRequired", "A reason is required to set an employee's leave entitlement.");

    public static readonly Error EntitlementDaysInvalid =
        Error.BadRequest("Leave.EntitlementDaysInvalid", "Entitlement days cannot be negative.");

    /// <summary>R2 (plan review): closes the review's H-2 finding before it could be reintroduced
    /// - the rebuilt entitlement endpoint has the identical shape H-2 exploited (gated on one
    /// permission, scope-checked against another), and R1 makes self always pass the scope check,
    /// so nothing else would stop a caller raising their own entitlement without this.</summary>
    public static readonly Error CannotSetOwnEntitlement =
        Error.Forbidden("Leave.CannotSetOwnEntitlement", "You cannot set your own leave entitlement.");
}
