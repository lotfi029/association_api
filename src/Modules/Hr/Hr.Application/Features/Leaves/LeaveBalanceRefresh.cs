using Hr.Domain;
using Hr.Domain.Enums;
using Hr.Domain.Scheduling;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

/// <summary>
/// H16's balance-integration seam for Approve/Cancel, ported from the source's real
/// `ILeaveBalanceService.CheckSufficiencyAsync`/`RefreshUsedDaysAsync` - confirmed by a dedicated
/// research pass against `LeaveBalanceService.cs`, not assumed. Two genuinely separate operations:
/// <see cref="GetOverageAsync"/> answers "would approving this leave exceed the balance" using the
/// CURRENT (pre-approval) <see cref="LeaveBalance.UsedDays"/>, called before <see cref="Leave.Approve"/>;
/// <see cref="RefreshUsedDaysAsync"/> recomputes <see cref="LeaveBalance.UsedDays"/> from scratch -
/// the sum of every currently-Approved leave's days for that employee/type/year - called AFTER a
/// status change that could have altered that set (Approve, or Cancel of a previously-Approved
/// leave). Never a delta/increment - a wrong write self-heals on the next status change instead of
/// compounding (matches <see cref="LeaveBalance.SetUsedDays"/>'s own H1 doc comment).
/// <para>
/// <b>An unlimited leave type (`AnnualBalanceDays &lt;= 0`) never gets a balance row at all</b> -
/// confirmed from the source: the sufficiency check returns "always sufficient" without reading
/// any row, and the refresh is a no-op. A leave type with no `LeaveBalance` row yet falls back to
/// `LeaveType.AnnualBalanceDays` as the entitlement (not zero) - the row is created lazily, on
/// first genuine use, exactly here.
/// </para>
/// <para>
/// <b>Not ported: the source's per-employee row lock</b> (H12-era, `UPDLOCK`/`HOLDLOCK` on
/// `LeaveBalances`, serializing two concurrent approvals racing the same balance). A deliberate,
/// disclosed simplification - this port accepts the same last-write-wins posture H10's Department
/// already established rather than introduce pessimistic locking infrastructure nothing else in
/// this module uses. See PROGRESS.md's H16 entry.
/// </para>
/// </summary>
internal static class LeaveBalanceRefresh
{
    /// <summary>Sums the overage across every calendar year <paramref name="leave"/> touches -
    /// zero when the type is unlimited or the leave fits entirely within its balance.</summary>
    public static async Task<decimal> GetOverageAsync(HrDbContext db, Leave leave, LeaveType leaveType, CancellationToken ct)
    {
        if (leaveType.AnnualBalanceDays <= 0)
        {
            return 0m;
        }

        decimal totalOverage = 0m;
        for (int year = leave.StartDate.Year; year <= leave.EndDate.Year; year++)
        {
            decimal daysInYear = DaysInYearFor(leave, (short)year);
            LeaveBalance? balance = await db.LeaveBalances.FindAsync([leave.EmployeeId, leave.LeaveTypeId, (short)year], ct);
            decimal entitled = balance?.EntitledDays ?? leaveType.AnnualBalanceDays;
            decimal alreadyUsed = balance?.UsedDays ?? 0m;
            totalOverage += Math.Max(0m, alreadyUsed + daysInYear - entitled);
        }

        return totalOverage;
    }

    public static async Task RefreshUsedDaysAsync(HrDbContext db, Guid employeeId, int leaveTypeId, short year, CancellationToken ct)
    {
        LeaveType? leaveType = await db.LeaveTypes.FindAsync([leaveTypeId], ct);
        if (leaveType is null || leaveType.AnnualBalanceDays <= 0)
        {
            return;
        }

        List<Leave> approvedLeaves = await db.Leaves
            .Where(l => l.EmployeeId == employeeId && l.LeaveTypeId == leaveTypeId && l.Status == LeaveStatus.Approved
                && l.StartDate.Year <= year && l.EndDate.Year >= year)
            .ToListAsync(ct);

        decimal usedDays = approvedLeaves.Sum(l => DaysInYearFor(l, year));

        LeaveBalance? balance = await db.LeaveBalances.FindAsync([employeeId, leaveTypeId, year], ct);
        if (balance is null)
        {
            Result<LeaveBalance> created = LeaveBalance.Create(employeeId, leaveTypeId, year, leaveType.AnnualBalanceDays);
            if (created.IsFailure)
            {
                return;
            }

            balance = created.Value!;
            db.LeaveBalances.Add(balance);
        }

        balance.SetUsedDays(usedDays);
    }

    private static decimal DaysInYearFor(Leave leave, short year)
    {
        if (leave.StartDate.Year == year && leave.EndDate.Year == year)
        {
            return leave.TotalDays;
        }

        (DateOnly subStart, DateOnly subEnd) = LeaveBalanceCalculator.ClampToYear(leave.StartDate, leave.EndDate, year);
        IReadOnlyDictionary<DateOnly, WorkingDayResult>? subRangeWorkingDays =
            subStart <= subEnd ? WorkingDayPolicy.Default.ResolveRange(subStart, subEnd) : null;

        return LeaveBalanceCalculator.DaysInYear(leave.StartDate, leave.EndDate, leave.HalfDay, leave.TotalDays, year, subRangeWorkingDays);
    }
}
