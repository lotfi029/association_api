using BuildingBlocks;
using BuildingBlocks.Discovery;
using BuildingBlocks.Persistence;
using Hr.Contracts;
using Hr.Domain.Identity;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure.Discovery;

/// <summary>DA-2: HR's search group — employees, only with <c>HR.Employees.View</c> and only those
/// <see cref="ScopeExtensions.ApplyScope(IQueryable{Employee}, ICurrentUser, IEmployeeContext, string)"/> leaves the caller
/// (org-wide / managed departments / self), matched on the Arabic name and the employee number (BS-A1b: no English names).</summary>
internal sealed class HrSearchSource(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext) : IGlobalSearchSource
{
    public async Task<IReadOnlyList<SearchGroup>> SearchAsync(string text, int take, CancellationToken ct = default)
    {
        if (!currentUser.HasPermission(HrPermissions.Employees.View))
        {
            return [];
        }

        string pattern = LikePattern.Contains(text)!;
        List<SearchHit> hits = await db.Users.ApplyScope(currentUser, employeeContext, HrPermissions.Employees.View)
            .Where(e => EF.Functions.ILike(e.FirstNameAr + " " + e.LastNameAr, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(e.EmployeeNumber, pattern, LikePattern.EscapeChar))
            .OrderBy(e => e.FirstNameAr).ThenBy(e => e.LastNameAr)
            .Take(take)
            .Select(e => new SearchHit(e.Id, e.FirstNameAr + " " + e.LastNameAr, e.EmployeeNumber, "employee"))
            .ToListAsync(ct);

        return hits.Count == 0 ? [] : [new SearchGroup("employees", "الموظفون", hits)];
    }
}
