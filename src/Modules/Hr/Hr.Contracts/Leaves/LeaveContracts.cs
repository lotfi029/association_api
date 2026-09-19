using BuildingBlocks.Messaging;

namespace Hr.Contracts.Leaves;

public sealed record LeaveSummary(
    Guid Id, Guid EmployeeId, string EmployeeName, int LeaveTypeId, string LeaveTypeNameAr,
    DateOnly StartDate, DateOnly EndDate, string HalfDay, decimal TotalDays, string Status,
    DateTimeOffset RequestedAt, string? DecisionReason);

public sealed record LeaveListPage(IReadOnlyList<LeaveSummary> Items, int TotalCount);

public sealed record LeaveDetail(
    Guid Id, Guid EmployeeId, string EmployeeName, int LeaveTypeId, string LeaveTypeNameAr,
    DateOnly StartDate, DateOnly EndDate, string HalfDay, decimal TotalDays, string? Reason,
    string Status, Guid RequestedBy, DateTimeOffset RequestedAt, Guid? DecidedBy, DateTimeOffset? DecidedAt,
    string? DecisionReason, bool BalanceOverridden);

/// <summary>HR.Leaves.View, scoped via <c>ApplyScope</c>. Not a literal port - WBF splits list
/// access into a Pending-only "approvals inbox" (<c>Leaves.Approve</c>-gated, H16 territory) and a
/// non-Pending "history" (<c>Leaves.View</c>-gated); H15 does not build Approve/Reject/Cancel yet,
/// so this unifies both into one <c>Leaves.View</c>-gated, optionally status-filtered list instead
/// of pre-building a Pending-only inbox screen ahead of the feature that would consume it. See
/// PROGRESS.md's H15 entry for the full reasoning - this is a documented design decision, not a
/// literal WBF citation.</summary>
public sealed record GetLeavesQuery(
    Guid? EmployeeId, int? LeaveTypeId, string? Status, DateOnly? From, DateOnly? To, int Page, int PageSize)
    : IQuery<LeaveListPage>;

/// <summary>HR.Leaves.View, scoped via <c>ApplyScope</c>. No literal WBF equivalent exists (no
/// single-record "get one leave" query anywhere in the source) - added on this project's own H9/
/// H14 precedent of a GetById beyond a CRUD entity's literal WBF shape.</summary>
public sealed record GetLeaveQuery(Guid Id) : IQuery<LeaveDetail>;

/// <summary>HR.Leaves.ViewOwn. No <c>ApplyScope</c> call - matches the source's own real
/// `GetMyLeavesAsync` exactly (its own comment: "same reasoning GetMyAttendanceHandler already
/// uses"), a genuinely separate handler+permission from the scoped queries above, not one query
/// serving both via scoping.</summary>
public sealed record GetMyLeavesQuery : IQuery<IReadOnlyList<LeaveSummary>>;

/// <summary>HR.Leaves.Request. Self-only, enforced in the handler (FR-LVE-002) - matches the
/// source's real `RequestLeaveCommand`/`RequestLeaveHandler` exactly, including that nothing else
/// in the stack stops this from naming someone else; the handler's own equality check is the only
/// thing that does.</summary>
public sealed record RequestLeaveCommand(
    Guid EmployeeId, int LeaveTypeId, DateOnly StartDate, DateOnly EndDate, string HalfDay, string? Reason) : ICommand<Guid>;

/// <summary>HR.Leaves.Create. HR/Admin creating a leave on an employee's behalf - matches the
/// source's real `CreateLeaveForEmployeeCommand`/`CreateLeaveForEmployeeHandler`: no self/scope
/// check at all, since `Leaves.Create` is HR/Admin-only in the seeded role claims and neither role
/// is ever scope-limited (the same reasoning H11's `CreateEmployeeCommand` already follows).</summary>
public sealed record CreateLeaveForEmployeeCommand(
    Guid EmployeeId, int LeaveTypeId, DateOnly StartDate, DateOnly EndDate, string HalfDay, string? Reason) : ICommand<Guid>;

/// <summary>HR.Leaves.Approve. FR-LVE-004: an employee can never approve their own leave, checked
/// unconditionally regardless of scope outcome (an org-wide HR/Admin approver is not excluded by
/// <c>ApplyScope</c>'s self-exclusion clause the way a scope-limited manager already is - matches
/// the source's own real reasoning for why this check exists independently).</summary>
public sealed record ApproveLeaveCommand(Guid LeaveId) : ICommand;

/// <summary>HR.Leaves.Reject. Same self-check as <see cref="ApproveLeaveCommand"/> - the source's
/// own comment: "a self-decided rejection makes no more procedural sense than a self-decided
/// approval." <c>Reason</c> is mandatory (<c>Leave.Reject</c>'s own H1 invariant).</summary>
public sealed record RejectLeaveCommand(Guid LeaveId, string Reason) : ICommand;

/// <summary>HR.Leaves.Cancel. FR-LVE-005: branches on ownership, not a single scoped query - an
/// employee cancelling their OWN leave only ever works while it is Pending, with no
/// <c>ApplyScope</c> call at all (it would wrongly exclude a legitimate self-cancel); cancelling
/// SOMEONE ELSE's leave requires being in scope (org-wide or their manager) AND the leave being
/// Approved AND not yet started (<c>StartDate &lt;= today</c> is already "started," per the
/// source's own cutoff - blocked, not just today-exclusive).</summary>
public sealed record CancelLeaveCommand(Guid LeaveId, string? Reason) : ICommand;

/// <summary>HR.Leaves.View, scoped like H11's employee reads (<c>Employees.View</c>, not
/// <c>Leaves.View</c> - matches the source's own real `GetEmployeeLeaveBalancesQuery` exactly:
/// "which employees' balances can I see" is the same question every <c>Employees.View</c>-scoped
/// read already answers; <c>LeaveBalance</c> has no <c>Employee</c> navigation to hang a
/// dedicated <c>ApplyScope</c> overload on). An out-of-scope <c>EmployeeId</c> resolves to an
/// empty list, not an error - matches the source's own documented choice exactly, confirmed by
/// research rather than assumed.</summary>
public sealed record LeaveBalanceItem(int LeaveTypeId, string LeaveTypeNameAr, short Year, decimal EntitledDays, decimal UsedDays, decimal RemainingDays);

public sealed record GetEmployeeLeaveBalancesQuery(Guid EmployeeId, short Year) : IQuery<IReadOnlyList<LeaveBalanceItem>>;

/// <summary>HR.Leaves.OverrideBalance. No WBF equivalent exists for this action at all (confirmed
/// absent by a dedicated H17 research pass) - a genuine, standing entitlement correction, distinct
/// from H16's per-leave <c>Leave.MarkBalanceOverridden</c> flag (set when an approver pushes a
/// single request through over budget). <c>Reason</c> is mandatory, following this project's own
/// H5 precedent for a permission-override-shaped action rather than a source citation. Creates the
/// balance row if none exists yet for that employee/type/year, using <c>NewEntitledDays</c> as the
/// initial entitlement.</summary>
public sealed record OverrideLeaveBalanceCommand(Guid EmployeeId, int LeaveTypeId, short Year, decimal NewEntitledDays, string Reason) : ICommand;

/// <summary>HR.Leaves.OverrideBalance. No WBF equivalent exists either (confirmed absent - the
/// closest thing, `CheckUsedDaysAsync`, is read-only and was only ever called from a developer CLI
/// tool, never a real feature). A manually-triggered call to the same self-healing recompute H16
/// already wired into Approve/Cancel (<c>LeaveBalanceRefresh.RefreshUsedDaysAsync</c>) - an admin
/// "fix drift" action, scoped to <c>UsedDays</c> only (not <c>EntitledDays</c> - it never touches
/// the entitlement, only resyncs the debit against currently-Approved leaves).</summary>
public sealed record RecalculateLeaveBalanceCommand(Guid EmployeeId, int LeaveTypeId, short Year) : ICommand;
