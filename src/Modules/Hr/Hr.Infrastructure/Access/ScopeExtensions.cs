using BuildingBlocks;
using Hr.Contracts;
using Hr.Domain;
using Hr.Domain.Identity;

namespace Hr.Infrastructure.Access;

/// <summary>
/// FR-SCP-001/BR-012 (CLAUDE.md's "manager scope" business rule). Ported from Association's real
/// <c>ScopeExtensions.ApplyScope</c>, three branches, unchanged in shape - a query helper, not a
/// <c>DbContext</c>-level global filter (a global filter would be wrong for the org-wide branch:
/// FR-SCP-003 requires org-wide readers to see everyone, including themselves and every other
/// manager's reports). Two overloads, not one generic method - <see cref="Employee"/> has
/// <c>DepartmentId</c> directly; <see cref="LeaveRequest"/> reaches it through its own
/// <c>Employee</c> navigation. (LEAVE-2: the <c>Leave</c> overload was renamed to
/// <c>LeaveRequest</c> alongside the rebuilt aggregate itself.)
/// <para>
/// This repository splits what Association's single <c>ICurrentUser</c> carries into two types
/// (<c>BuildingBlocks.ICurrentUser</c> for authentication/permissions, <c>Hr.Contracts.IEmployeeContext</c>
/// for HR-specific scope data) - H1's own decision, not new here. Both are passed explicitly
/// rather than one combined parameter.
/// </para>
/// <para>
/// <b>Lives in <c>Hr.Infrastructure</c>, not <c>Hr.Application</c> as the plan originally said.</b>
/// This project's reference direction is one-way (<c>Hr.Application</c> references
/// <c>Hr.Infrastructure</c>, never the reverse, since H3) - every other <c>DbContext</c>-touching
/// access helper (<see cref="EmployeeContext"/>, <c>AccessRails</c>,
/// <c>EffectivePermissionService</c>) already lives here for the same reason. A future
/// <c>Hr.Application</c> feature handler can still call this freely; nothing in
/// <c>Hr.Infrastructure</c> could have called it from the other placement.
/// </para>
/// </summary>
internal static class ScopeExtensions
{
    public static IQueryable<Employee> ApplyScope(
        this IQueryable<Employee> query, ICurrentUser currentUser, IEmployeeContext employeeContext, string viewAllPermission)
    {
        if (currentUser.HasPermission(viewAllPermission) && !employeeContext.IsScopeLimitedFor(viewAllPermission))
        {
            return query;
        }

        if (employeeContext.ManagedDepartmentIds.Count > 0)
        {
            return query.Where(e => employeeContext.ManagedDepartmentIds.Contains(e.DepartmentId) && e.Id != employeeContext.EmployeeId);
        }

        return query.Where(e => e.Id == employeeContext.EmployeeId);
    }

    public static IQueryable<LeaveRequest> ApplyScope(
        this IQueryable<LeaveRequest> query, ICurrentUser currentUser, IEmployeeContext employeeContext, string viewAllPermission)
    {
        if (currentUser.HasPermission(viewAllPermission) && !employeeContext.IsScopeLimitedFor(viewAllPermission))
        {
            return query;
        }

        if (employeeContext.ManagedDepartmentIds.Count > 0)
        {
            return query.Where(l =>
                employeeContext.ManagedDepartmentIds.Contains(l.Employee.DepartmentId) && l.EmployeeId != employeeContext.EmployeeId);
        }

        return query.Where(l => l.EmployeeId == employeeContext.EmployeeId);
    }
}
