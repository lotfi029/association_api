using Hr.Contracts;
using Hr.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure;

/// <summary>
/// KS-A1 (S10): <see cref="ILeaveDirectory"/> - approved vacations covering a date. The Arabic kind
/// names are the two fixed <see cref="LeaveKind"/> values (LEAVE-2 removed the admin-configurable
/// leave-type table, so there is no stored name to read).
/// <para>
/// <b>AMS0002-exempt, per-method</b>: reads <c>DbSet&lt;LeaveRequest&gt;</c> with no scope gate. It is an
/// org-wide directory for another module (like <see cref="EmployeeDirectory"/>, never caller-scoped): the
/// kitchen staff dashboard asks only "is this staff member away today" for the kitchen's own staff list,
/// and the contract returns nothing beyond kind and dates. Listed in Hr's non-handler-helper list in
/// CLAUDE.md.
/// </para>
/// </summary>
internal sealed class LeaveDirectory(HrDbContext db) : ILeaveDirectory
{
    private const string AnnualNameAr = "إجازة اعتيادية";
    private const string UnpaidNameAr = "إجازة بدون أجر";

#pragma warning disable AMS0002 // org-wide directory for another module - see class doc comment
    public async Task<IReadOnlyList<OnLeaveRef>> GetOnLeaveAsync(IReadOnlyCollection<Guid> employeeIds, DateOnly date, CancellationToken ct = default)
    {
        var rows = await db.LeaveRequests.AsNoTracking()
            .Where(l => employeeIds.Contains(l.EmployeeId)
                && l.Status == LeaveRequestStatus.Approved
                && (l.Kind == LeaveKind.AnnualVacation || l.Kind == LeaveKind.UnpaidVacation)
                && l.StartDate <= date && l.EndDate >= date)
            .Select(l => new { l.EmployeeId, l.Kind, l.StartDate, l.EndDate })
            .ToListAsync(ct);

        return [.. rows.Select(r => new OnLeaveRef(
            r.EmployeeId, r.Kind == LeaveKind.AnnualVacation ? AnnualNameAr : UnpaidNameAr, r.StartDate, r.EndDate))];
    }
#pragma warning restore AMS0002
}
