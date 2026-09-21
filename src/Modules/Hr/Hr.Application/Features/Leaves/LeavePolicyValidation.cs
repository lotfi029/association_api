using System.Globalization;
using Hr.Contracts.Leaves;
using Hr.Domain;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

/// <summary>
/// C5: "Enforce at both request time and approve time. Request time is for the user; approve time
/// is authoritative, because balance and policy can both change in between." One shared
/// implementation, called from <see cref="RequestLeaveHandler"/>/<see cref="CreateLeaveForEmployeeHandler"/>
/// (before the row is persisted) AND from <see cref="ApproveLeaveHandler"/> (before the transition,
/// unconditionally - there is no approve-over-budget escape hatch in the rebuilt domain, unlike
/// the deleted <c>OverrideBalance</c>-gated approve path).
/// <para>
/// The request being validated is never double-counted: at request time it does not exist yet; at
/// approve time it is still <see cref="LeaveRequestStatus.Pending"/> when this runs (the caller
/// checks before calling <c>Approve</c>), and both sums here filter to
/// <see cref="LeaveRequestStatus.Approved"/> only.
/// </para>
/// <para>
/// <b>AMS0002-exempt (FIX-5), on the three methods below that read <c>db.LeaveRequests</c>/
/// <c>db.EmployeeLeaveEntitlements</c>:</b> every caller has already authorised
/// <paramref name="employeeId"/> before delegating here - <c>RequestLeaveHandler</c>/
/// <c>CreateLeaveForEmployeeHandler</c> both scope-check (self-check or <c>ScopeGuard</c>) before
/// calling <see cref="LeaveRequestCreation.CreateAsync"/>, which calls this; <c>ApproveLeaveHandler</c>
/// scope-checks the fetched <see cref="LeaveRequest"/> before calling this against its own
/// <c>EmployeeId</c>. This module has no independent authority to re-derive - it is a pure policy
/// calculation over an id the caller already cleared.
/// </para>
/// </summary>
internal static class LeavePolicyValidation
{
#pragma warning disable AMS0002
    public static async Task<Result> ValidateHourlyAsync(
        HrDbContext db, Guid employeeId, DateOnly date, decimal hours, CancellationToken ct)
    {
        LeavePolicySettings policy = await ReadPolicyAsync(db, ct);

        if (hours > policy.MaxHoursPerRequest)
        {
            return Result.Failure(LeaveErrors.MaxHoursPerRequestExceeded(hours, policy.MaxHoursPerRequest));
        }

        DateOnly monthStart = new(date.Year, date.Month, 1);
        DateOnly monthEnd = monthStart.AddMonths(1).AddDays(-1);
        decimal usedThisMonth = await db.LeaveRequests
            .Where(r => r.EmployeeId == employeeId && r.Kind == LeaveKind.HourlyPermission
                && r.Status == LeaveRequestStatus.Approved && r.StartDate >= monthStart && r.StartDate <= monthEnd)
            .SumAsync(r => (decimal?)r.Hours, ct) ?? 0m;

        if (usedThisMonth + hours > policy.MaxHoursPerMonth)
        {
            return Result.Failure(LeaveErrors.MaxHoursPerMonthExceeded(usedThisMonth, hours, policy.MaxHoursPerMonth));
        }

        return Result.Success();
    }

    public static async Task<Result> ValidateAnnualAsync(
        HrDbContext db, Guid employeeId, DateOnly startDate, decimal days, CancellationToken ct)
    {
        short year = (short)startDate.Year;
        decimal entitlement = await ReadEntitlementAsync(db, employeeId, year, ct);

        DateOnly yearStart = new(year, 1, 1);
        DateOnly yearEnd = new(year, 12, 31);
        decimal used = await db.LeaveRequests
            .Where(r => r.EmployeeId == employeeId && r.Kind == LeaveKind.AnnualVacation
                && r.Status == LeaveRequestStatus.Approved && r.StartDate >= yearStart && r.StartDate <= yearEnd)
            .SumAsync(r => (decimal?)r.Days, ct) ?? 0m;

        if (used + days > entitlement)
        {
            // C5: a distinct error, not a generic conflict - the client shows "submit as unpaid
            // instead" (LeaveErrors.AnnualBalanceExceeded's own doc comment).
            return Result.Failure(LeaveErrors.AnnualBalanceExceeded(days, entitlement - used));
        }

        return Result.Success();
    }

    /// <summary>The employee's entitlement for <paramref name="year"/> - an
    /// <see cref="EmployeeLeaveEntitlement"/> override if one exists, otherwise the global
    /// <c>Leave.Annual.DefaultDays</c> setting. Also the single-employee equivalent of
    /// <c>GetLeaveSummaryHandler</c>'s own correlated-subquery version of this same lookup - kept
    /// as a separate, simple two-query method here because this is a per-request policy check,
    /// not a report; the summary query's own N-employees-in-one-statement constraint does not
    /// apply.</summary>
    public static async Task<decimal> ReadEntitlementAsync(HrDbContext db, Guid employeeId, short year, CancellationToken ct)
    {
        decimal? overridden = await db.EmployeeLeaveEntitlements
            .Where(e => e.EmployeeId == employeeId && e.Year == year)
            .Select(e => (decimal?)e.Days)
            .FirstOrDefaultAsync(ct);
        if (overridden is not null)
        {
            return overridden.Value;
        }

        return await ReadDefaultAnnualDaysAsync(db, ct);
    }
#pragma warning restore AMS0002

    /// <summary>FIX-9: <c>CultureInfo.InvariantCulture</c> - every setting value is written by
    /// <c>int.ToString()</c>/<c>decimal.ToString()</c> (invariant, ASCII digits), but the request
    /// culture at read time is negotiated from <c>Accept-Language</c> and defaults to <c>ar</c>
    /// (B3), which makes an unqualified <c>decimal.TryParse</c> read under Arabic number
    /// formatting - latent today only because nothing has yet written a non-integer value, but a
    /// one-line hardening worth doing regardless of whether it has bitten anyone yet.</summary>
    public static async Task<decimal> ReadDefaultAnnualDaysAsync(HrDbContext db, CancellationToken ct)
    {
        string? raw = await db.Settings
            .Where(s => s.Key == SettingKeys.LeaveAnnualDefaultDays)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal defaultDays) ? defaultDays : 21m;
    }

    public static async Task<LeavePolicySettings> ReadPolicyAsync(HrDbContext db, CancellationToken ct)
    {
        Dictionary<string, string> settings = await db.Settings
            .Where(s => s.Key.StartsWith("Leave."))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);

        return new LeavePolicySettings(
            MaxHoursPerRequest: ReadInt(settings, SettingKeys.LeavePermissionMaxHoursPerRequest, 4),
            MaxHoursPerMonth: ReadInt(settings, SettingKeys.LeavePermissionMaxHoursPerMonth, 12),
            DefaultAnnualDays: ReadInt(settings, SettingKeys.LeaveAnnualDefaultDays, 21));
    }

    private static int ReadInt(Dictionary<string, string> settings, string key, int fallback) =>
        settings.TryGetValue(key, out string? raw)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : fallback;
}
