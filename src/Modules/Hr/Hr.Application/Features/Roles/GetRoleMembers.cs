using BuildingBlocks;
using BuildingBlocks.Messaging;
using Hr.Contracts;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Roles;

/// <summary>Identity.Roles.View. The rows come from <c>UserManager.GetUsersInRoleAsync</c>, not a raw
/// <c>db.Users</c> query - deliberately: "who holds this role" is an org-wide question (an
/// Identity/Roles administration read, not a manager-facing employee list), so ApplyScope (H8) must
/// not narrow it. <c>db.Users</c> is read only for <c>MayOpen</c>, and there scoped: which of the
/// members this reader could open with <c>GetEmployeeQuery</c>, by the same permission and scope.</summary>
internal sealed class GetRoleMembersHandler(
    HrDbContext db, RoleManager<AppRole> roleManager, UserManager<Employee> userManager, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : IQueryHandler<GetRoleMembersQuery, IReadOnlyList<RoleMember>>
{
    public async Task<Result<IReadOnlyList<RoleMember>>> HandleAsync(GetRoleMembersQuery query, CancellationToken ct = default)
    {
        AppRole? role = await roleManager.FindByIdAsync(query.RoleId.ToString());
        if (role is null)
        {
            return Result.Failure<IReadOnlyList<RoleMember>>(RoleErrors.NotFound);
        }

        IList<Employee> members = await userManager.GetUsersInRoleAsync(role.Name!);

        Guid[] departmentIds = [.. members.Select(e => e.DepartmentId).Distinct()];
        Dictionary<Guid, string> departments = await db.Departments
            .Where(d => departmentIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.NameAr, ct);

        HashSet<Guid> mayOpen = [];
        if (currentUser.HasPermission(HrPermissions.Employees.View))
        {
            Guid[] memberIds = [.. members.Select(e => e.Id)];
            mayOpen = await db.Users
                .ApplyScope(currentUser, employeeContext, HrPermissions.Employees.View)
                .Where(e => memberIds.Contains(e.Id))
                .Select(e => e.Id)
                .ToHashSetAsync(ct);
        }

        List<RoleMember> result = [.. members
            .OrderBy(e => e.EmployeeNumber)
            .Select(e => new RoleMember(
                e.Id, e.EmployeeNumber, e.FirstNameAr, e.LastNameAr,
                e.EmploymentStatus.ToString(), e.HasSystemAccess, departments[e.DepartmentId], mayOpen.Contains(e.Id)))];

        return Result.Success<IReadOnlyList<RoleMember>>(result);
    }
}
