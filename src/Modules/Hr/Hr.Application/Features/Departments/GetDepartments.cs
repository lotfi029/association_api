using BuildingBlocks;
using BuildingBlocks.Messaging;
using Hr.Contracts;
using Hr.Contracts.Departments;
using Hr.Domain;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Departments;

/// <summary>HR.Departments.View. Manager names resolved via <c>UserManager.Users</c>
/// (<c>IQueryable&lt;Employee&gt;</c>), not <c>HrDbContext.Users</c> (<c>DbSet&lt;Employee&gt;</c>)
/// - the same reasoning H4/H5/H9's identical choice already established: this reads a handful of
/// specific, already-known employee ids (the departments' own managers), not a manager-scoped
/// employee list, so it should never enter AMS0002's watched shape at all.</summary>
internal sealed class GetDepartmentsHandler(HrDbContext db, UserManager<Employee> userManager)
    : IQueryHandler<GetDepartmentsQuery, IReadOnlyList<DepartmentSummary>>
{
    public async Task<Result<IReadOnlyList<DepartmentSummary>>> HandleAsync(GetDepartmentsQuery query, CancellationToken ct = default)
    {
        IQueryable<Department> departments = db.Departments;
        if (!query.IncludeInactive)
        {
            departments = departments.Where(d => d.IsActive);
        }

        var rows = await departments
            .OrderBy(d => d.Code)
            .Select(d => new { d.Id, d.Code, d.NameAr, d.ManagerId, d.IsActive })
            .ToListAsync(ct);

        List<Guid> managerIds = [.. rows.Where(d => d.ManagerId.HasValue).Select(d => d.ManagerId!.Value).Distinct()];
        Dictionary<Guid, string> managerNames = await userManager.Users
            .Where(u => managerIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstNameAr, u.LastNameAr })
            .ToDictionaryAsync(u => u.Id, u => $"{u.FirstNameAr} {u.LastNameAr}", ct);

        List<DepartmentSummary> summaries = [.. rows.Select(d => new DepartmentSummary(
            d.Id, d.Code, d.NameAr, d.ManagerId,
            d.ManagerId.HasValue && managerNames.TryGetValue(d.ManagerId.Value, out string? name) ? name : null,
            d.IsActive))];

        return Result.Success<IReadOnlyList<DepartmentSummary>>(summaries);
    }
}

/// <summary>HR.Employees.View, not HR.Departments.View - the Employees screen's own department
/// picker, active departments only. Every department is listed (a new employee may go to any of them); the count of people is
/// the caller's own scope, and stays null outside it.</summary>
internal sealed class GetDepartmentLookupHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : IQueryHandler<GetDepartmentLookupQuery, IReadOnlyList<DepartmentLookupItem>>
{
    public async Task<Result<IReadOnlyList<DepartmentLookupItem>>> HandleAsync(GetDepartmentLookupQuery query, CancellationToken ct = default)
    {
        Dictionary<Guid, int> counts = await db.Users
            .ApplyScope(currentUser, employeeContext, HrPermissions.Employees.View)
            .GroupBy(e => e.DepartmentId)
            .Select(g => new { DepartmentId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.DepartmentId, g => g.Count, ct);
        bool orgWide = ScopeExtensions.IsOrgWide(currentUser, employeeContext, HrPermissions.Employees.View);

        var rows = await db.Departments
            .Where(d => d.IsActive)
            .OrderBy(d => d.Code)
            .Select(d => new { d.Id, d.Code, d.NameAr, d.ManagerId, d.IsActive })
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<DepartmentLookupItem>>([.. rows.Select(d => new DepartmentLookupItem(
            d.Id, d.Code, d.NameAr, d.ManagerId, null, d.IsActive,
            counts.TryGetValue(d.Id, out int count) ? count
                : orgWide || employeeContext.ManagedDepartmentIds.Contains(d.Id) ? 0 : null))]);
    }
}
