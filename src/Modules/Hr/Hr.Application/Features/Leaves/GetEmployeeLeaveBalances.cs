using BuildingBlocks;
using BuildingBlocks.Messaging;
using Hr.Contracts;
using Hr.Contracts.Leaves;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

/// <summary>
/// LEAVE-2: rewritten in place (kept the file/class name rather than deleting it) - this used to
/// be the deleted per-leave-type balance list; it is now <c>GET /api/leaves/summary/{employeeId}</c>,
/// the drawer C7 asks for: the same totals as one <see cref="LeaveSummaryRow"/>, plus the
/// employee's full request history. HR.Leaves.View, scoped like <see cref="GetLeaveSummaryHandler"/>
/// against <see cref="Employee"/> (not <see cref="LeaveRequest"/> - "which employees can I see"
/// is the same question <c>Employees.View</c>-scoped reads already answer, and there is no single
/// leave request here to scope against). An out-of-scope <c>employeeId</c> resolves to
/// <see cref="EmployeeErrors.NotFound"/>, matching every other scoped by-id read.
/// <para>
/// <b>FIX-8:</b> <c>today</c>/<c>year</c>/<c>monthStart</c> are derived from
/// <see cref="LeaveCalendar.Today"/> (Egypt local time), not raw UTC - see
/// <see cref="LeaveCalendar"/>'s own doc comment and <see cref="GetLeaveSummaryHandler"/>'s
/// identical correction for the full reasoning.
/// </para>
/// </summary>
internal sealed class GetEmployeeLeaveBalancesHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : IQueryHandler<GetEmployeeLeaveSummaryQuery, EmployeeLeaveSummaryDetail>
{
    public async Task<Result<EmployeeLeaveSummaryDetail>> HandleAsync(GetEmployeeLeaveSummaryQuery query, CancellationToken ct = default)
    {
        Employee? employee = await db.Users
            .ApplyScope(currentUser, employeeContext, HrPermissions.Leaves.View)
            .FirstOrDefaultAsync(e => e.Id == query.EmployeeId, ct);
        if (employee is null)
        {
            return Result.Failure<EmployeeLeaveSummaryDetail>(EmployeeErrors.NotFound);
        }

        DateOnly today = LeaveCalendar.Today(timeProvider);
        short year = (short)today.Year;
        DateOnly yearStart = new(year, 1, 1);
        DateOnly yearEnd = new(year, 12, 31);
        DateOnly monthStart = new(today.Year, today.Month, 1);
        DateOnly monthEnd = monthStart.AddMonths(1).AddDays(-1);

        decimal entitlement = await LeavePolicyValidation.ReadEntitlementAsync(db, query.EmployeeId, year, ct);
        LeavePolicySettings policy = await LeavePolicyValidation.ReadPolicyAsync(db, ct);

        decimal annualUsed = await db.LeaveRequests
            .Where(r => r.EmployeeId == query.EmployeeId && r.Kind == LeaveKind.AnnualVacation && r.Status == LeaveRequestStatus.Approved
                && r.StartDate >= yearStart && r.StartDate <= yearEnd)
            .SumAsync(r => (decimal?)r.Days, ct) ?? 0m;

        decimal unpaidDays = await db.LeaveRequests
            .Where(r => r.EmployeeId == query.EmployeeId && r.Kind == LeaveKind.UnpaidVacation && r.Status == LeaveRequestStatus.Approved
                && r.StartDate >= yearStart && r.StartDate <= yearEnd)
            .SumAsync(r => (decimal?)r.Days, ct) ?? 0m;

        decimal permissionHours = await db.LeaveRequests
            .Where(r => r.EmployeeId == query.EmployeeId && r.Kind == LeaveKind.HourlyPermission && r.Status == LeaveRequestStatus.Approved
                && r.StartDate >= monthStart && r.StartDate <= monthEnd)
            .SumAsync(r => (decimal?)r.Hours, ct) ?? 0m;

        int pendingCount = await db.LeaveRequests.CountAsync(r => r.EmployeeId == query.EmployeeId && r.Status == LeaveRequestStatus.Pending, ct);

        List<LeaveRequestSummary> history = await db.LeaveRequests
            .Where(r => r.EmployeeId == query.EmployeeId)
            .OrderByDescending(r => r.RequestedAt)
            .Select(r => new LeaveRequestSummary(
                r.Id, r.EmployeeId, employee.FirstNameAr + " " + employee.LastNameAr, r.Kind.ToString(),
                r.StartDate, r.EndDate, r.StartTime, r.EndTime, r.Days, r.Hours, r.Reason, r.Status.ToString(),
                r.RequestedBy, r.RequestedAt, r.DecisionReason))
            .ToListAsync(ct);

        return Result.Success(new EmployeeLeaveSummaryDetail(
            employee.Id, employee.FirstNameAr + " " + employee.LastNameAr,
            annualUsed, entitlement, entitlement - annualUsed,
            unpaidDays, permissionHours, policy.MaxHoursPerMonth,
            pendingCount, history));
    }
}
