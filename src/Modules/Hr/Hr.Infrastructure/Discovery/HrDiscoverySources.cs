using BuildingBlocks;
using BuildingBlocks.Discovery;
using BuildingBlocks.Persistence;
using Hr.Contracts;
using Hr.Domain;
using Hr.Domain.Enums;
using Hr.Domain.Identity;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure.Discovery;

/// <summary>DA-2: HR's search group — employees, only with <c>HR.Employees.View</c> and only those
/// <see cref="ScopeExtensions.ApplyScope(IQueryable{Employee}, ICurrentUser, IEmployeeContext, string)"/> leaves the caller
/// (org-wide / managed departments / self), matched on the Arabic and English names and the employee number.</summary>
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
                || EF.Functions.ILike(e.EmployeeNumber, pattern, LikePattern.EscapeChar)
                || e.FirstNameEn != null && EF.Functions.ILike(e.FirstNameEn + " " + e.LastNameEn, pattern, LikePattern.EscapeChar))
            .OrderBy(e => e.FirstNameAr).ThenBy(e => e.LastNameAr)
            .Take(take)
            .Select(e => new SearchHit(e.Id, e.FirstNameAr + " " + e.LastNameAr, e.EmployeeNumber, "employee"))
            .ToListAsync(ct);

        return hits.Count == 0 ? [] : [new SearchGroup("employees", "الموظفون", hits)];
    }
}

/// <summary>DA-3: HR's activity — leave requests (submitted, and decided: approved / rejected / cancelled) from the
/// request's own stamps (there is no separate history table), only with <c>HR.Leaves.View</c> and only the requests
/// <c>ApplyScope</c> leaves the caller.</summary>
internal sealed class HrActivitySource(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext) : IRecentActivitySource
{
    private static readonly Dictionary<LeaveKind, string> KindAr = new()
    {
        [LeaveKind.AnnualVacation] = "إجازة سنوية",
        [LeaveKind.UnpaidVacation] = "إجازة بدون أجر",
        [LeaveKind.HourlyPermission] = "إذن بالساعات",
    };

    private static readonly Dictionary<LeaveRequestStatus, string> DecisionAr = new()
    {
        [LeaveRequestStatus.Approved] = "اعتُمد",
        [LeaveRequestStatus.Rejected] = "رُفض",
        [LeaveRequestStatus.Cancelled] = "أُلغي",
    };

    public async Task<IReadOnlyList<ActivityEntry>> RecentAsync(int take, CancellationToken ct = default)
    {
        if (!currentUser.HasPermission(HrPermissions.Leaves.View))
        {
            return [];
        }

        IQueryable<LeaveRequest> scoped = db.LeaveRequests.ApplyScope(currentUser, employeeContext, HrPermissions.Leaves.View);

        var requested = await scoped
            .OrderByDescending(r => r.RequestedAt).Take(take)
            .Select(r => new { r.Id, r.Kind, At = r.RequestedAt, Actor = (Guid?)r.RequestedBy, Name = r.Employee.FirstNameAr + " " + r.Employee.LastNameAr })
            .ToListAsync(ct);
        var decided = await scoped
            .Where(r => r.DecidedAt != null)
            .OrderByDescending(r => r.DecidedAt).Take(take)
            .Select(r => new { r.Id, r.Kind, r.Status, At = r.DecidedAt!.Value, Actor = r.DecidedBy, Name = r.Employee.FirstNameAr + " " + r.Employee.LastNameAr })
            .ToListAsync(ct);

        IEnumerable<ActivityEntry> events = requested
            .Select(r => new ActivityEntry(r.At.UtcDateTime, r.Actor, $"طلب {KindAr.GetValueOrDefault(r.Kind, "إجازة")} — {r.Name}", "/leaves"))
            .Concat(decided.Select(r => new ActivityEntry(
                r.At.UtcDateTime, r.Actor, $"{DecisionAr.GetValueOrDefault(r.Status, "حُسم")} طلب {KindAr.GetValueOrDefault(r.Kind, "إجازة")} — {r.Name}", "/leaves")));
        return events.OrderByDescending(e => e.AtUtc).Take(take).ToList();
    }
}
