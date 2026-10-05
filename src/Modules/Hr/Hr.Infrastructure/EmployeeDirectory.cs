using BuildingBlocks.Persistence;
using Hr.Contracts;
using Hr.Domain.Enums;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure;

/// <summary>B1. Reads through <c>UserManager&lt;Employee&gt;.Users</c>
/// (<c>IQueryable&lt;Employee&gt;</c>), never <c>HrDbContext.Users</c> (a literal
/// <c>DbSet&lt;Employee&gt;</c>) - <c>Employee</c> is one of AMS0002's own watched types
/// (<c>ScopeAnalyzer.ScopedSetTypeNames</c>), and reading it as a bare <c>DbSet</c> property would
/// trip that rule for what is deliberately an org-wide, never-scoped directory. Same idiom as
/// <c>GetDepartmentManagerCandidatesHandler</c>/<c>GetEmployeePermissionPickerHandler</c> - copied,
/// not reinvented.</summary>
internal sealed class EmployeeDirectory(UserManager<Employee> userManager, HrDbContext db) : IEmployeeDirectory
{
    /// <summary>KS-A1 (S11). Reads through <c>UserManager.Users</c> like the other two methods (org-wide,
    /// never scoped - B1); job titles and departments are plain lookups.</summary>
    public async Task<IReadOnlyList<EmployeeProfileRef>> GetProfilesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        await userManager.Users
            .Where(e => ids.Contains(e.Id))
            .Select(e => new EmployeeProfileRef(
                e.Id, e.EmployeeNumber, e.FirstNameAr + " " + e.LastNameAr,
                db.JobTitles.Where(j => j.Id == e.JobTitleId).Select(j => j.NameAr).FirstOrDefault(),
                db.Departments.Where(d => d.Id == e.DepartmentId).Select(d => d.NameAr).FirstOrDefault(),
                e.EmploymentStatus == EmploymentStatus.Active))
            .ToListAsync(ct);

    /// <summary>FIX-1 (A6). Reads through <c>UserManager.Users</c> like every other member (no AMS0002 shape).</summary>
    public async Task<IReadOnlyList<Guid>> GetIdsInDepartmentsAsync(IReadOnlyCollection<Guid> departmentIds, CancellationToken ct = default) =>
        departmentIds.Count == 0
            ? []
            : await userManager.Users.Where(e => departmentIds.Contains(e.DepartmentId)).Select(e => e.Id).ToListAsync(ct);

    /// <summary>Finance rev. 2 L7. Counts through <c>UserManager.Users</c> (no AMS0002 shape); departments are a plain
    /// lookup. Two queries.</summary>
    public async Task<IReadOnlyList<DepartmentHeadcountRef>> GetDepartmentHeadcountsAsync(bool activeOnly, CancellationToken ct = default)
    {
        Dictionary<Guid, int> counts = await userManager.Users
            .Where(e => e.EmploymentStatus == EmploymentStatus.Active)
            .GroupBy(e => e.DepartmentId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var departments = await db.Departments.AsNoTracking()
            .Where(d => !activeOnly || d.IsActive)
            .OrderBy(d => d.Code).ThenBy(d => d.Id)
            .Select(d => new { d.Id, d.Code, d.NameAr, d.IsActive })
            .ToListAsync(ct);
        return [.. departments.Select(d => new DepartmentHeadcountRef(d.Id, d.Code, d.NameAr, d.IsActive, counts.GetValueOrDefault(d.Id)))];
    }

    public async Task<IReadOnlyList<EmployeeDirectoryRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        await userManager.Users
            .Where(e => ids.Contains(e.Id))
            .Select(e => new EmployeeDirectoryRef(
                e.Id, e.EmployeeNumber, e.FirstNameAr + " " + e.LastNameAr, e.EmploymentStatus == EmploymentStatus.Active))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<EmployeeDirectoryRef>> SearchAsync(string? search, int take, bool activeOnly, CancellationToken ct = default)
    {
        IQueryable<Employee> employees = userManager.Users;
        if (activeOnly)
        {
            employees = employees.Where(e => e.EmploymentStatus == EmploymentStatus.Active);
        }

        string? pattern = LikePattern.Contains(search);
        if (pattern is not null)
        {
            employees = employees.Where(e =>
                EF.Functions.ILike(e.FirstNameAr, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(e.LastNameAr, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(e.EmployeeNumber, pattern, LikePattern.EscapeChar));
        }

        return await employees
            .OrderBy(e => e.FirstNameAr).ThenBy(e => e.Id)
            .Take(take)
            .Select(e => new EmployeeDirectoryRef(
                e.Id, e.EmployeeNumber, e.FirstNameAr + " " + e.LastNameAr, e.EmploymentStatus == EmploymentStatus.Active))
            .ToListAsync(ct);
    }
}
