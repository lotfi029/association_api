using BuildingBlocks;
using BuildingBlocks.Messaging;
using Hr.Contracts;
using Hr.Contracts.Leaves;
using Hr.Domain.Enums;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

/// <summary>
/// HR.Leaves.View, scoped via <c>ApplyScope</c> against <see cref="Employee"/> - "which employees'
/// summaries can I see" is the same question every <c>Employees.View</c>-shaped scoped read
/// already answers, and <c>ApplyScope</c>'s <see cref="LeaveRequest"/> overload has no independent
/// meaning here (there is no single leave request to scope against - this is a per-employee
/// rollup). C7's own instruction: "project straight to the DTO with grouped aggregates. Never
/// load requests and sum them in memory, and never issue one query per employee."
/// <para>
/// One <c>Select</c> over the scoped employee query, with five correlated subqueries (annual
/// used, unpaid days, permission hours this month, pending count, last request date) - one SQL
/// statement, not N+1, but genuinely linear in the number of in-scope employees (five subqueries
/// evaluated per row), not constant - verified with <c>EXPLAIN (ANALYZE, BUFFERS)</c>, not assumed
/// from "one statement" alone (see PROGRESS.md's LEAVE-2 entry). Date RANGES
/// (<c>StartDate &gt;= yearStart &amp;&amp; StartDate &lt;= yearEnd</c>), never
/// <c>StartDate.Year == year</c>, so the <c>(EmployeeId, Kind, Status, StartDate)</c> index stays
/// usable.
/// </para>
/// <para>
/// The annual default (<c>Leave.Annual.DefaultDays</c>) is read ONCE, before the query, not per
/// row - the per-employee <see cref="EmployeeLeaveEntitlement"/> override is read inside the
/// projection as a correlated subquery, and the two are combined (<c>Entitlement ?? default</c>)
/// on the already-materialized rows, because the default is configuration, not a column any SQL
/// join could see.
/// </para>
/// <para>
/// <b>FIX-8:</b> <c>today</c>/<c>year</c>/<c>monthStart</c> are now derived from
/// <see cref="LeaveCalendar.Today"/> (Egypt local time), not raw UTC - this used to disagree with
/// <see cref="CancelLeaveHandler"/>'s own local-time "already started" check, which could put this
/// report's monthly/annual totals a day (or a month, or a year, at a month/year boundary) behind
/// what was actually true locally. See <see cref="LeaveCalendar"/>'s own doc comment for the full
/// reasoning.
/// </para>
/// </summary>
internal sealed class GetLeaveSummaryHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : IQueryHandler<GetLeaveSummaryQuery, IReadOnlyList<LeaveSummaryRow>>
{
    public async Task<Result<IReadOnlyList<LeaveSummaryRow>>> HandleAsync(GetLeaveSummaryQuery query, CancellationToken ct = default)
    {
        DateOnly today = LeaveCalendar.Today(timeProvider);
        short year = (short)today.Year;
        DateOnly yearStart = new(year, 1, 1);
        DateOnly yearEnd = new(year, 12, 31);
        DateOnly monthStart = new(today.Year, today.Month, 1);
        DateOnly monthEnd = monthStart.AddMonths(1).AddDays(-1);

        decimal defaultAnnualDays = await LeavePolicyValidation.ReadDefaultAnnualDaysAsync(db, ct);
        LeavePolicySettings policy = await LeavePolicyValidation.ReadPolicyAsync(db, ct);

        IQueryable<Employee> employees = db.Users.ApplyScope(currentUser, employeeContext, HrPermissions.Leaves.View);

        var rows = await employees
            .OrderBy(e => e.FirstNameAr).ThenBy(e => e.LastNameAr)
            .Select(e => new
            {
                e.Id,
                e.EmployeeNumber,
                EmployeeName = e.FirstNameAr + " " + e.LastNameAr,
                DepartmentNameAr = e.Department.NameAr,
                Entitlement = db.EmployeeLeaveEntitlements
                    .Where(x => x.EmployeeId == e.Id && x.Year == year)
                    .Select(x => (decimal?)x.Days)
                    .FirstOrDefault(),
                AnnualUsed = db.LeaveRequests
                    .Where(r => r.EmployeeId == e.Id && r.Kind == LeaveKind.AnnualVacation && r.Status == LeaveRequestStatus.Approved
                        && r.StartDate >= yearStart && r.StartDate <= yearEnd)
                    .Sum(r => (decimal?)r.Days),
                UnpaidDays = db.LeaveRequests
                    .Where(r => r.EmployeeId == e.Id && r.Kind == LeaveKind.UnpaidVacation && r.Status == LeaveRequestStatus.Approved
                        && r.StartDate >= yearStart && r.StartDate <= yearEnd)
                    .Sum(r => (decimal?)r.Days),
                PermissionHours = db.LeaveRequests
                    .Where(r => r.EmployeeId == e.Id && r.Kind == LeaveKind.HourlyPermission && r.Status == LeaveRequestStatus.Approved
                        && r.StartDate >= monthStart && r.StartDate <= monthEnd)
                    .Sum(r => (decimal?)r.Hours),
                PendingCount = db.LeaveRequests.Count(r => r.EmployeeId == e.Id && r.Status == LeaveRequestStatus.Pending),
                LastRequestDate = db.LeaveRequests.Where(r => r.EmployeeId == e.Id).Max(r => (DateOnly?)r.StartDate),
            })
            .ToListAsync(ct);

        List<LeaveSummaryRow> result = [.. rows.Select(r =>
        {
            decimal entitlement = r.Entitlement ?? defaultAnnualDays;
            decimal annualUsed = r.AnnualUsed ?? 0m;
            return new LeaveSummaryRow(
                r.Id, r.EmployeeNumber, r.EmployeeName, r.DepartmentNameAr,
                annualUsed, entitlement, entitlement - annualUsed,
                r.UnpaidDays ?? 0m, r.PermissionHours ?? 0m, policy.MaxHoursPerMonth,
                r.PendingCount, r.LastRequestDate);
        })];

        return Result.Success<IReadOnlyList<LeaveSummaryRow>>(result);
    }
}
