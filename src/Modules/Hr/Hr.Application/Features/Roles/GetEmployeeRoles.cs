using BuildingBlocks.Messaging;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Roles;

/// <summary>HR.Employees.AssignRoles, not Identity.Roles.View - the inverse of
/// <see cref="GetRoleMembersQuery"/>, part of the employee-detail role-assignment surface rather
/// than the roles-administration screen (matches the source exactly).</summary>
internal sealed class GetEmployeeRolesHandler(HrDbContext db, UserManager<Employee> userManager)
    : IQueryHandler<GetEmployeeRolesQuery, IReadOnlyList<RoleSummary>>
{
    public async Task<Result<IReadOnlyList<RoleSummary>>> HandleAsync(GetEmployeeRolesQuery query, CancellationToken ct = default)
    {
        Employee? employee = await userManager.FindByIdAsync(query.EmployeeId.ToString());
        if (employee is null)
        {
            return Result.Failure<IReadOnlyList<RoleSummary>>(EmployeeErrors.NotFound);
        }

        IList<string> roleNames = await userManager.GetRolesAsync(employee);

        List<RoleSummary> roles = await db.Roles
            .Where(r => r.Name != null && roleNames.Contains(r.Name))
            .OrderBy(r => r.Name)
            .Select(r => new RoleSummary(r.Id, r.Name!, r.NameAr, r.Description, r.IsSystemRole))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<RoleSummary>>(roles);
    }
}
