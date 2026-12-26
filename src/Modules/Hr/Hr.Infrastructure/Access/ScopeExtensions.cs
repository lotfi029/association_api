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
/// manager's reports). One overload - <see cref="Employee"/> has <c>DepartmentId</c> directly. (HR-REDESIGN: the <c>LeaveRequest</c> overload left with the
/// leave feature.)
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
    /// <summary>The first branch of <see cref="ApplyScope"/>: the caller sees everyone.</summary>
    public static bool IsOrgWide(ICurrentUser currentUser, IEmployeeContext employeeContext, string viewAllPermission) =>
        currentUser.HasPermission(viewAllPermission) && !employeeContext.IsScopeLimitedFor(viewAllPermission);

    public static IQueryable<Employee> ApplyScope(
        this IQueryable<Employee> query, ICurrentUser currentUser, IEmployeeContext employeeContext, string viewAllPermission)
    {
        if (IsOrgWide(currentUser, employeeContext, viewAllPermission))
        {
            return query;
        }

        if (employeeContext.ManagedDepartmentIds.Count > 0)
        {
            return query.Where(e => employeeContext.ManagedDepartmentIds.Contains(e.DepartmentId) && e.Id != employeeContext.EmployeeId);
        }

        return query.Where(e => e.Id == employeeContext.EmployeeId);
    }
}
