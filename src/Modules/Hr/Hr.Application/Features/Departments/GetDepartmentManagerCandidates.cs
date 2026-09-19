using BuildingBlocks.Messaging;
using Hr.Contracts.Departments;
using Hr.Domain.Enums;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Departments;

/// <summary>HR.Departments.AssignManager. The assign-manager screen's own minimal picker - active
/// employees only, matching the source exactly (no further restriction, e.g. already managing
/// another department is not excluded). Goes through <c>UserManager.Users</c>
/// (<c>IQueryable&lt;Employee&gt;</c>), not <c>HrDbContext.Users</c>, for the same
/// AMS0002-avoidance reason as every other org-wide picker in this module.</summary>
internal sealed class GetDepartmentManagerCandidatesHandler(UserManager<Employee> userManager)
    : IQueryHandler<GetDepartmentManagerCandidatesQuery, IReadOnlyList<EmployeeRef>>
{
    public async Task<Result<IReadOnlyList<EmployeeRef>>> HandleAsync(
        GetDepartmentManagerCandidatesQuery query, CancellationToken ct = default)
    {
        List<EmployeeRef> candidates = await userManager.Users
            .Where(u => u.EmploymentStatus == EmploymentStatus.Active)
            .OrderBy(u => u.FirstNameAr)
            .Select(u => new EmployeeRef(u.Id, u.FirstNameAr + " " + u.LastNameAr, u.EmployeeNumber))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<EmployeeRef>>(candidates);
    }
}
