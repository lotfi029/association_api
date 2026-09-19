using Hr.Domain.Errors;
using SharedKernel;

namespace Hr.Domain;

/// <summary>
/// Yearly balance ledger (FR-LVE-008). Composite key <c>(EmployeeId, LeaveTypeId, Year)</c>, no
/// surrogate id. Created lazily on first use (H17) - a leave approved for a year with no existing
/// row creates one, entitlement taken from the leave type's <c>AnnualBalanceDays</c> at that
/// moment. <see cref="UsedDays"/> is cached and derived, never incremented in place -
/// <see cref="SetUsedDays"/> replaces it with a freshly recomputed sum, so a wrong write
/// self-heals on the next status change instead of compounding.
/// </summary>
internal sealed class LeaveBalance
{
    private LeaveBalance()
    {
    }

    private LeaveBalance(Guid employeeId, int leaveTypeId, short year, decimal entitledDays)
    {
        EmployeeId = employeeId;
        LeaveTypeId = leaveTypeId;
        Year = year;
        EntitledDays = entitledDays;
        UsedDays = 0m;
    }

    public Guid EmployeeId { get; private set; }
    public int LeaveTypeId { get; private set; }
    public short Year { get; private set; }
    public decimal EntitledDays { get; private set; }
    public decimal UsedDays { get; private set; }

    /// <summary>H17's OverrideBalance - null until an admin explicitly overrides
    /// <see cref="EntitledDays"/> (<see cref="SetEntitledDays"/>), never set by the lazy-creation
    /// path or by <see cref="SetUsedDays"/>'s own recompute.</summary>
    public string? Reason { get; private set; }

    /// <summary>The lazy-creation path. <paramref name="entitledDays"/> is the leave type's
    /// <c>AnnualBalanceDays</c> at the moment of creation - never called for a type whose
    /// <c>AnnualBalanceDays</c> is 0 (unlimited types get no row at all; the caller checks that
    /// before calling, since a value of 0 here would be indistinguishable from a real zero
    /// entitlement).</summary>
    public static Result<LeaveBalance> Create(Guid employeeId, int leaveTypeId, short year, decimal entitledDays)
    {
        if (entitledDays <= 0)
        {
            return Result.Failure<LeaveBalance>(LeaveErrors.EntitledDaysInvalid);
        }

        return new LeaveBalance(employeeId, leaveTypeId, year, entitledDays);
    }

    /// <summary>Replaces, never adjusts by a delta - the caller recomputes the whole sum of this
    /// year's Approved leaves and passes the result.</summary>
    public void SetUsedDays(decimal usedDays) => UsedDays = usedDays;

    /// <summary>
    /// H17's OverrideBalance feature - raises or lowers the entitlement itself. Distinct from
    /// <see cref="Leave.MarkBalanceOverridden"/> (H16's per-leave "approved over budget" flag,
    /// set on the <c>Leave</c> row when an approver used <c>HR.Leaves.OverrideBalance</c> to push
    /// a single request through) - this method is for a genuine, standing entitlement correction.
    /// No WBF source exists for this action at all (confirmed absent by a dedicated H17 research
    /// pass - WBF's <c>LeaveBalance</c> has no equivalent method, and no FR requirement describes
    /// an admin manually editing an entitlement number). The mandatory <paramref name="reason"/>
    /// follows this project's own H5 precedent instead (<c>GrantOverrideCommand</c>/
    /// <c>DenyOverrideCommand</c> both require one), not a source citation.
    /// <para>
    /// Returns <see cref="Result"/> rather than throwing - H1's original version threw
    /// <see cref="ArgumentOutOfRangeException"/> for a negative value, but a caller-supplied
    /// negative entitlement is exactly the kind of expected business failure CLAUDE.md's own rule
    /// says must be a <c>Result</c> error, never thrown; corrected here while the method's own
    /// signature was already changing for the new <paramref name="reason"/> parameter.
    /// </para>
    /// </summary>
    public Result SetEntitledDays(decimal entitledDays, string reason)
    {
        if (entitledDays < 0)
        {
            return Result.Failure(LeaveErrors.EntitledDaysInvalid);
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Result.Failure(LeaveErrors.OverrideReasonRequired);
        }

        EntitledDays = entitledDays;
        Reason = reason.Trim();
        return Result.Success();
    }
}
