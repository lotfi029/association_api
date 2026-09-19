using BuildingBlocks.Messaging;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using SharedKernel;

namespace Hr.Application.Features.Roles;

/// <summary>Identity.Roles.View. Goes through <c>UserManager.GetUsersInRoleAsync</c>, not a raw
/// <c>db.Users</c> query - deliberately, so this listing (an Identity/Roles administration read,
/// not a manager-facing employee list) never touches AMS0002's watched shape at all. It genuinely
/// should not be narrowed by ApplyScope (H8) - "who holds this role" is an org-wide question - so
/// the right answer is code that is never in AMS0002's scope to begin with, not a suppression of
/// it.</summary>
internal sealed class GetRoleMembersHandler(RoleManager<AppRole> roleManager, UserManager<Employee> userManager)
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

        List<RoleMember> result = [.. members
            .OrderBy(e => e.EmployeeNumber)
            .Select(e => new RoleMember(
                e.Id, e.EmployeeNumber, e.FirstNameAr, e.LastNameAr, e.FirstNameEn, e.LastNameEn,
                e.EmploymentStatus.ToString(), e.HasSystemAccess))];

        return Result.Success<IReadOnlyList<RoleMember>>(result);
    }
}
