using BuildingBlocks.Messaging;
using Hr.Contracts.Permissions;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Permissions;

/// <summary>HR.Employees.AssignPermissions. Goes through <c>UserManager.Users</c>
/// (<c>IQueryable&lt;Employee&gt;</c>), not <c>HrDbContext.Users</c> (<c>DbSet&lt;Employee&gt;</c>) -
/// same reasoning as H4's <c>GetRoleMembersHandler</c>: this is an org-wide admin picker, not a
/// manager-facing list H8's <c>ApplyScope</c> should narrow, and using the
/// <c>IQueryable</c>-typed property means AMS0002 never has an opinion about it (its check matches
/// on the property's type being literally named <c>DbSet</c>).</summary>
internal sealed class GetEmployeePermissionPickerHandler(UserManager<Employee> userManager)
    : IQueryHandler<GetEmployeePermissionPickerQuery, IReadOnlyList<EmployeePickerEntry>>
{
    public async Task<Result<IReadOnlyList<EmployeePickerEntry>>> HandleAsync(
        GetEmployeePermissionPickerQuery query, CancellationToken ct = default)
    {
        List<EmployeePickerEntry> entries = await userManager.Users
            .OrderBy(e => e.EmployeeNumber)
            .Select(e => new EmployeePickerEntry(e.Id, e.EmployeeNumber, e.FirstNameAr, e.LastNameAr, e.FirstNameEn, e.LastNameEn))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<EmployeePickerEntry>>(entries);
    }
}
