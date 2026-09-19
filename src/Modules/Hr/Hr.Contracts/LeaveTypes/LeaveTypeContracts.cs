using BuildingBlocks.Messaging;

namespace Hr.Contracts.LeaveTypes;

public sealed record LeaveTypeSummary(
    int Id, string NameAr, string? NameEn, bool IsPaid, bool RequiresApproval, bool AllowsHalfDay,
    decimal AnnualBalanceDays, bool IsActive);

public sealed record GetLeaveTypesQuery : IQuery<IReadOnlyList<LeaveTypeSummary>>;

public sealed record GetLeaveTypeQuery(int Id) : IQuery<LeaveTypeSummary>;

/// <summary>FR-LVE-001. <c>AnnualBalanceDays</c> of 0 means unlimited - a negative value is
/// rejected, zero is not (matches <c>Hr.Domain.LeaveType</c>'s own H1 doc comment).</summary>
public sealed record CreateLeaveTypeCommand(
    string NameAr, string? NameEn, bool IsPaid, bool RequiresApproval, bool AllowsHalfDay,
    decimal AnnualBalanceDays) : ICommand<int>;

/// <summary>All seven managed fields, including <c>IsActive</c> - there is no separate
/// deactivate permission for leave types (only View/Create/Update, matching the source: no
/// soft-delete column beyond the plain <c>IsActive</c> flag, no second command).</summary>
public sealed record UpdateLeaveTypeCommand(
    int Id, string NameAr, string? NameEn, bool IsPaid, bool RequiresApproval, bool AllowsHalfDay,
    decimal AnnualBalanceDays, bool IsActive) : ICommand;
