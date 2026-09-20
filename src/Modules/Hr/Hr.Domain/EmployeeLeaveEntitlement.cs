using Hr.Domain.Errors;
using Hr.Domain.Identity;
using SharedKernel;

namespace Hr.Domain;

/// <summary>
/// LEAVE-2/C7. An optional per-employee override of <c>Leave.Annual.DefaultDays</c> for one
/// calendar year - <c>(EmployeeId, Year)</c> unique. No row means the global default setting
/// applies; nothing pre-creates one per employee. Mandatory <see cref="Reason"/>, following this
/// project's own H5/H17 precedent for a permission-override-shaped action rather than a WBF
/// citation - this action has no WBF equivalent at all.
/// </summary>
internal sealed class EmployeeLeaveEntitlement : Entity
{
    private EmployeeLeaveEntitlement()
    {
    }

    private EmployeeLeaveEntitlement(Guid employeeId, short year, decimal days, string reason, Guid setBy, DateTimeOffset setAt)
    {
        EmployeeId = employeeId;
        Year = year;
        Days = days;
        Reason = reason;
        SetBy = setBy;
        SetAt = setAt;
    }

    public Guid EmployeeId { get; private set; }
    public short Year { get; private set; }
    public decimal Days { get; private set; }
    public string Reason { get; private set; } = null!;
    public Guid SetBy { get; private set; }
    public DateTimeOffset SetAt { get; private set; }

    public Employee Employee { get; private set; } = null!;

    public static Result<EmployeeLeaveEntitlement> Create(
        Guid employeeId, short year, decimal days, string reason, Guid setBy, DateTimeOffset now)
    {
        Error? reasonError = ValidateReason(reason);
        if (reasonError is not null)
        {
            return Result.Failure<EmployeeLeaveEntitlement>(reasonError);
        }

        Error? daysError = ValidateDays(days);
        if (daysError is not null)
        {
            return Result.Failure<EmployeeLeaveEntitlement>(daysError);
        }

        return new EmployeeLeaveEntitlement(employeeId, year, days, reason.Trim(), setBy, now);
    }

    public Result SetDays(decimal days, string reason, Guid setBy, DateTimeOffset now)
    {
        Error? reasonError = ValidateReason(reason);
        if (reasonError is not null)
        {
            return Result.Failure(reasonError);
        }

        Error? daysError = ValidateDays(days);
        if (daysError is not null)
        {
            return Result.Failure(daysError);
        }

        Days = days;
        Reason = reason.Trim();
        SetBy = setBy;
        SetAt = now;
        return Result.Success();
    }

    private static Error? ValidateReason(string reason) =>
        string.IsNullOrWhiteSpace(reason) ? LeaveErrors.EntitlementReasonRequired : null;

    private static Error? ValidateDays(decimal days) =>
        days < 0 ? LeaveErrors.EntitlementDaysInvalid : null;
}
