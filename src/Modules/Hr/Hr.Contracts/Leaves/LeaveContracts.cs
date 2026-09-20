using BuildingBlocks.Messaging;

namespace Hr.Contracts.Leaves;

// C7 - one row per request, in a list.
public sealed record LeaveRequestSummary(
    Guid Id, Guid EmployeeId, string EmployeeName, string Kind, DateOnly StartDate, DateOnly EndDate,
    TimeOnly? StartTime, TimeOnly? EndTime, decimal Days, decimal Hours, string? Reason, string Status,
    Guid RequestedBy, DateTimeOffset RequestedAt, string? DecisionReason);

public sealed record LeaveRequestListPage(IReadOnlyList<LeaveRequestSummary> Items, int TotalCount);

/// <summary>HR.Leaves.View, scoped via <c>ApplyScope</c>. <c>EmployeeId</c> is an optional
/// filter on top of scope, not a replacement for it. No single-request GetById query - the C7
/// route table names 11 endpoints and a GetById is not one of them; unlike H9/H14/H15's own
/// beyond-WBF GetById precedent, this domain's endpoint list is the owner's own spec, not a port
/// question, so nothing is added beyond what was asked.</summary>
public sealed record GetLeaveRequestsQuery(
    Guid? EmployeeId, string? Kind, string? Status, DateOnly? From, DateOnly? To, int Page, int PageSize)
    : IQuery<LeaveRequestListPage>;

/// <summary>HR.Leaves.ViewOwn.</summary>
public sealed record GetMyLeaveRequestsQuery : IQuery<IReadOnlyList<LeaveRequestSummary>>;

/// <summary>HR.Leaves.Request. Self-only (FR-LVE-002-equivalent), enforced in the handler -
/// nothing else in the stack stops this command from naming someone else.</summary>
public sealed record RequestLeaveCommand(
    Guid EmployeeId, string Kind, DateOnly StartDate, DateOnly EndDate, TimeOnly? StartTime, TimeOnly? EndTime, string? Reason)
    : ICommand<Guid>;

/// <summary>HR.Leaves.Create. HR/Admin creating a request on an employee's behalf - no self/scope
/// check, matching <c>RequestLeaveCommand</c>'s own WBF-sourced asymmetry (H11's
/// <c>CreateEmployeeCommand</c> precedent).</summary>
public sealed record CreateLeaveForEmployeeCommand(
    Guid EmployeeId, string Kind, DateOnly StartDate, DateOnly EndDate, TimeOnly? StartTime, TimeOnly? EndTime, string? Reason)
    : ICommand<Guid>;

/// <summary>HR.Leaves.Approve. Self-approval is checked unconditionally, before the status check
/// - an org-wide approver is not excluded by <c>ApplyScope</c>'s self-exclusion clause the way a
/// scope-limited manager already is.</summary>
public sealed record ApproveLeaveRequestCommand(Guid Id) : ICommand;

/// <summary>HR.Leaves.Reject. Same self-check as <see cref="ApproveLeaveRequestCommand"/>.
/// <c>Reason</c> is mandatory.</summary>
public sealed record RejectLeaveRequestCommand(Guid Id, string Reason) : ICommand;

/// <summary>HR.Leaves.Cancel. Branches on ownership, not a single scoped query - the caller's own
/// Pending request cancels with no <c>ApplyScope</c> call at all (it would wrongly exclude a
/// legitimate self-cancel); someone else's Approved-and-not-yet-started request requires being in
/// scope.</summary>
public sealed record CancelLeaveRequestCommand(Guid Id, string? Reason) : ICommand;

// C7 - GET /api/leaves/summary. One row per in-scope employee, projected straight to the DTO with
// grouped aggregates - see GetLeaveSummaryHandler's own doc comment for the query shape and why it
// is never N+1.
public sealed record LeaveSummaryRow(
    Guid EmployeeId, string EmployeeNumber, string EmployeeName, string DepartmentNameAr,
    decimal AnnualUsed, decimal AnnualEntitlement, decimal AnnualRemaining,
    decimal UnpaidDays, decimal PermissionHoursThisMonth, decimal PermissionHoursCap,
    int PendingCount, DateOnly? LastRequestDate);

/// <summary>HR.Leaves.View, scoped via <c>ApplyScope</c>. Always "now" (current year for annual,
/// current month for permission hours) - the prototype has no date picker for this screen.</summary>
public sealed record GetLeaveSummaryQuery : IQuery<IReadOnlyList<LeaveSummaryRow>>;

// C7 - GET /api/leaves/summary/{employeeId}. The drawer: the same totals as one LeaveSummaryRow,
// plus this employee's full request history.
public sealed record EmployeeLeaveSummaryDetail(
    Guid EmployeeId, string EmployeeName,
    decimal AnnualUsed, decimal AnnualEntitlement, decimal AnnualRemaining,
    decimal UnpaidDays, decimal PermissionHoursThisMonth, decimal PermissionHoursCap,
    int PendingCount, IReadOnlyList<LeaveRequestSummary> History);

/// <summary>HR.Leaves.View, scoped via <c>ApplyScope</c> against the employee row (this reads
/// like an employee lookup, not a leave-request lookup - <c>LeaveBalance</c>'s deleted
/// predecessor had no <c>Employee</c> navigation to hang a dedicated overload on either, and the
/// same reasoning still applies: "which employees' summaries can I see" is the same question
/// every <c>Employees.View</c>-scoped read already answers).</summary>
public sealed record GetEmployeeLeaveSummaryQuery(Guid EmployeeId) : IQuery<EmployeeLeaveSummaryDetail>;

// C7/C8 - PUT /api/employees/{id}/leave-entitlement. HR.Leaves.SetEntitlement (renamed from
// OverrideBalance - see HrPermissions.Leaves.SetEntitlement's own doc comment).
public sealed record SetLeaveEntitlementCommand(Guid EmployeeId, short Year, decimal Days, string Reason) : ICommand;

// C1 - GET/PUT /api/leaves/policy. Settings.View/Settings.Update, matching the established
// Policy feature's own shape (Hr.Contracts.Policy.PasswordPolicySettings).
public sealed record LeavePolicySettings(int MaxHoursPerRequest, int MaxHoursPerMonth, int DefaultAnnualDays);

public sealed record GetLeavePolicyQuery : IQuery<LeavePolicySettings>;

public sealed record UpdateLeavePolicyCommand(LeavePolicySettings Settings) : ICommand;
