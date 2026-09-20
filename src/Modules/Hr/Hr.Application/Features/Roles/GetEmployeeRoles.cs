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

/// <summary>HR.Employees.AssignRoles, not Identity.Roles.View - the inverse of
/// <see cref="GetRoleMembersQuery"/>, part of the employee-detail role-assignment surface rather
/// than the roles-administration screen (matches the source exactly). SEC-2/B1: now scope-checked
/// via <c>ScopeGuard</c> - previously invisible to AMS0002 because it reaches employees only
/// through <c>UserManager.FindByIdAsync</c>, never a watched <c>DbSet&lt;Employee&gt;</c> access;
/// closed by SEC-2/B2's broadened rule (b), which keys off the query's own <c>EmployeeId</c>
/// member instead. R1 lets a caller read their own roles this way without needing a separate
/// carve-out.</summary>
internal sealed class GetEmployeeRolesHandler(HrDbContext db, UserManager<Employee> userManager, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : IQueryHandler<GetEmployeeRolesQuery, IReadOnlyList<RoleSummary>>
{
    public async Task<Result<IReadOnlyList<RoleSummary>>> HandleAsync(GetEmployeeRolesQuery query, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, query.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return Result.Failure<IReadOnlyList<RoleSummary>>(scoped.Error);
        }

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
