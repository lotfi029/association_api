using Hr.Domain;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

/// <summary>
/// LEAVE-2. The one real creation path both <see cref="RequestLeaveHandler"/> (self-service,
/// <c>HR.Leaves.Request</c>) and <see cref="CreateLeaveForEmployeeHandler"/> (HR/Admin,
/// <c>HR.Leaves.Create</c>) call - replaces the deleted <c>LeaveCreation</c>, same shape: two
/// permission-gated entry points sharing one creation path.
/// <para>
/// C5: policy validation runs here, AFTER <see cref="LeaveRequest.Create"/>'s structural check
/// succeeds and BEFORE the row is persisted - hourly permissions check
/// <see cref="LeavePolicyValidation.ValidateHourlyAsync"/> (per-request and per-month caps),
/// annual vacation checks <see cref="LeavePolicyValidation.ValidateAnnualAsync"/> (the entitlement
/// balance, with its own "submit as unpaid instead" error), unpaid vacation has no cap at all
/// (C5: "date validation only").
/// </para>
/// <para>
/// C6: a read-then-write overlap pre-check, backstopped by the two <c>EXCLUDE</c> constraints
/// added in the C11 migration (never a per-day unique-index the way the deleted domain's
/// <c>leave_days</c> table provided it) - a caught <c>23P01</c> on either constraint collapses to
/// the same <see cref="LeaveErrors.Overlap"/> the pre-check would have returned.
/// <b>Not <c>23505</c></b> - a real bug, found only by actually removing the pre-check and
/// re-running, not by reading the code: a GiST <c>EXCLUDE</c> constraint violation raises
/// PostgreSQL's <c>23P01</c> ("exclusion_violation"), a different SQLSTATE from the
/// <c>23505</c> ("unique_violation") the deleted domain's per-day unique index used to raise. The
/// first cut copied the old catch clause verbatim; with the pre-check removed for the
/// verification, the exception escaped uncaught as a 500 instead of the intended
/// <see cref="LeaveErrors.Overlap"/> - proof the pre-check alone had been carrying this, exactly
/// the failure mode this verification step exists to catch.
/// </para>
/// <para>
/// <b>AMS0002-exempt (FIX-5/FIX-6):</b> both callers scope-check <paramref name="employeeId"/>
/// before delegating here - <see cref="RequestLeaveHandler"/> via its self-equality check plus
/// <c>ScopeGuard.EnsureInScopeAsync</c>, <see cref="CreateLeaveForEmployeeHandler"/> via
/// <c>ScopeGuard.EnsureInScopeAsync</c> alone (added in FIX-6, closing the gap that previously made
/// this suppression premature - see that session's own doc comment on the caller). Left
/// unsuppressed and firing through FIX-5 deliberately, so this suppression is justified by a scope
/// check that exists, not one that was merely planned.
/// </para>
/// </summary>
internal static class LeaveRequestCreation
{
    private const string VacationOverlapConstraintName = "ex_leave_requests_vacation_overlap";
    private const string HourlyOverlapConstraintName = "ex_leave_requests_hourly_overlap";

#pragma warning disable AMS0002
    public static async Task<Result<Guid>> CreateAsync(
        HrDbContext db, TimeProvider timeProvider, Guid employeeId, LeaveKind kind, DateOnly startDate, DateOnly endDate,
        TimeOnly? startTime, TimeOnly? endTime, string? reason, Guid requestedBy, CancellationToken ct)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        Result<LeaveRequest> created = LeaveRequest.Create(
            employeeId, kind, startDate, endDate, startTime, endTime, reason, requestedBy, now);
        if (created.IsFailure)
        {
            return Result.Failure<Guid>(created.Error);
        }

        LeaveRequest leaveRequest = created.Value!;

        Result policyResult = kind switch
        {
            LeaveKind.HourlyPermission => await LeavePolicyValidation.ValidateHourlyAsync(db, employeeId, startDate, leaveRequest.Hours, ct),
            LeaveKind.AnnualVacation => await LeavePolicyValidation.ValidateAnnualAsync(db, employeeId, startDate, leaveRequest.Days, ct),
            _ => Result.Success(),
        };
        if (policyResult.IsFailure)
        {
            return Result.Failure<Guid>(policyResult.Error);
        }

        bool overlaps = kind == LeaveKind.HourlyPermission
            ? await db.LeaveRequests.AnyAsync(r =>
                r.EmployeeId == employeeId && r.Kind == LeaveKind.HourlyPermission
                && (r.Status == LeaveRequestStatus.Pending || r.Status == LeaveRequestStatus.Approved)
                && r.StartDate == startDate && r.StartTime! < endTime && r.EndTime! > startTime, ct)
            : await db.LeaveRequests.AnyAsync(r =>
                r.EmployeeId == employeeId && (r.Kind == LeaveKind.AnnualVacation || r.Kind == LeaveKind.UnpaidVacation)
                && (r.Status == LeaveRequestStatus.Pending || r.Status == LeaveRequestStatus.Approved)
                && r.StartDate <= endDate && r.EndDate >= startDate, ct);
        if (overlaps)
        {
            return Result.Failure<Guid>(LeaveErrors.Overlap);
        }

        db.LeaveRequests.Add(leaveRequest);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: "23P01" } pg
            && (pg.ConstraintName == VacationOverlapConstraintName || pg.ConstraintName == HourlyOverlapConstraintName))
        {
            return Result.Failure<Guid>(LeaveErrors.Overlap);
        }

        return Result.Success(leaveRequest.Id);
    }
#pragma warning restore AMS0002
}
