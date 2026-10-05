using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

/// <summary>
/// RV6 (HR-M5, HR-M6): what an employee's create or update refers to must be real.
/// <list type="bullet">
/// <item>The department, job title and contract type must exist (404, was a 23503 → 500) and, when newly chosen, be
/// active (409, was accepted silently). An employee already in a since-deactivated department can still be edited.</item>
/// <item>An email must be unused (409 <c>Employee.EmailTaken</c>): a duplicate made login-by-email throw on
/// <c>SingleOrDefault</c> (500) for both accounts. Backed by the partial unique index on <c>NormalizedEmail</c>
/// (migration <c>RV6UniqueNormalizedEmail</c>); <c>RequireUniqueEmail</c> stays false, because Identity would then demand
/// an email on every user update and stamp bumps of email-less employees would fail.</item>
/// </list>
/// The caller passes its own <paramref name="users"/> query (its <c>db.Users</c>), so this helper reads no watched set itself.
/// </summary>
internal static class EmployeeReferenceRules
{
    public static async Task<Result> CheckAsync(
        HrDbContext db, IQueryable<Employee> users, Guid? employeeId, Guid departmentId, int jobTitleId, int contractTypeId, string? email,
        (Guid DepartmentId, int JobTitleId, int ContractTypeId)? current, CancellationToken ct)
    {
        var department = await db.Departments.Where(d => d.Id == departmentId).Select(d => new { d.IsActive }).FirstOrDefaultAsync(ct);
        if (department is null)
        {
            return Result.Failure(DepartmentErrors.NotFound);
        }

        if (!department.IsActive && current?.DepartmentId != departmentId)
        {
            return Result.Failure(DepartmentErrors.Inactive);
        }

        var jobTitle = await db.JobTitles.Where(j => j.Id == jobTitleId).Select(j => new { j.IsActive }).FirstOrDefaultAsync(ct);
        if (jobTitle is null)
        {
            return Result.Failure(LookupErrors.JobTitleNotFound);
        }

        if (!jobTitle.IsActive && current?.JobTitleId != jobTitleId)
        {
            return Result.Failure(LookupErrors.JobTitleInactive);
        }

        var contractType = await db.ContractTypes.Where(c => c.Id == contractTypeId).Select(c => new { c.IsActive }).FirstOrDefaultAsync(ct);
        if (contractType is null)
        {
            return Result.Failure(LookupErrors.ContractTypeNotFound);
        }

        if (!contractType.IsActive && current?.ContractTypeId != contractTypeId)
        {
            return Result.Failure(LookupErrors.ContractTypeInactive);
        }

        if (!string.IsNullOrWhiteSpace(email))
        {
            string normalized = email.ToUpperInvariant(); // the same normalization as Employee.Create/Update
            if (await users.AnyAsync(u => u.NormalizedEmail == normalized && u.Id != employeeId, ct))
            {
                return Result.Failure(EmployeeErrors.EmailTaken);
            }
        }

        return Result.Success();
    }
}
