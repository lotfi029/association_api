using BuildingBlocks;
using BuildingBlocks.Messaging;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

/// <summary>
/// Self-service, no permission (endpoint: bare `.RequireAuthorization()`, H3's third AMS0001
/// gate) - "currently has an open session" is not a permission the registry models, matching the
/// source's own `[AllowAnonymousOperation]` reasoning on the equivalent handler exactly.
/// <para>
/// <b>Deliberately does not call <c>ApplyScope</c> - a real AMS0002 carve-out, not an oversight.</b>
/// <c>ApplyScope</c>'s managed-department branch excludes the caller's own row by construction
/// (<c>e.Id != employeeContext.EmployeeId</c>, H8) - a manager viewing their own profile through a
/// scoped query would always resolve to "not found". This is the ONE route to a manager's own
/// record for exactly that reason (H1's plan note, confirmed by hand in H8's verification #10).
/// Suppressed with the project's standard pattern rather than routed through <c>ApplyScope</c>.
/// </para>
/// </summary>
#pragma warning disable AMS0002 // self is always in scope of one's own profile - see remarks above
internal sealed class GetMyProfileHandler(HrDbContext db, ICurrentUser currentUser) : IQueryHandler<GetMyProfileQuery, MyProfile>
{
    public async Task<Result<MyProfile>> HandleAsync(GetMyProfileQuery query, CancellationToken ct = default)
    {
        var employeeId = Guid.Parse(currentUser.UserId!);

        MyProfile? profile = await db.Users
            .Where(e => e.Id == employeeId)
            .Select(e => new MyProfile(
                e.FirstNameAr + " " + e.LastNameAr, e.EmployeeNumber, e.Email, e.PhoneNumber,
                e.Department.NameAr, e.JobTitle.NameAr, e.ContractType.NameAr, e.HireDate,
                e.EmploymentStatus.ToString(), e.DateOfBirth, e.ProfileImageFileId))
            .FirstOrDefaultAsync(ct);

        return profile is null
            ? Result.Failure<MyProfile>(EmployeeErrors.NotFound)
            : Result.Success(profile);
    }
}
#pragma warning restore AMS0002
