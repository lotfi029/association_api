using Hr.Domain;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Scheduling;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

/// <summary>
/// The one real creation path both <see cref="RequestLeaveHandler"/> (self-service,
/// <c>HR.Leaves.Request</c>) and <see cref="CreateLeaveForEmployeeHandler"/> (HR/Admin,
/// <c>HR.Leaves.Create</c>) call - matches the source's own shape exactly: two permission-gated
/// entry points sharing one `ILeaveService.CreateAsync`, not two independent implementations.
/// <para>
/// FR-LVE-008: day count via <see cref="WorkingDayPolicy.ResolveRange"/> +
/// <see cref="LeaveBalanceCalculator.CalculateTotalDays"/>, resolved here (the handler) since
/// <c>Hr.Domain</c> may reference nothing but <c>SharedKernel</c> and cannot do this itself
/// (<see cref="Leave"/>'s own H1 doc comment). FR-LVE-006: overlap against Pending/Approved only,
/// checked here AND backstopped by <c>leave_days</c>' filtered unique index (H2) for the real
/// check-then-insert race - a caught <c>23505</c> on that exact constraint collapses to the same
/// <see cref="LeaveErrors.Overlap"/> the pre-check would have returned.
/// </para>
/// <para>
/// FR-LVE-003: a <c>RequiresApproval = false</c> leave type auto-approves immediately, via the
/// SAME <see cref="Leave.Approve"/> method H16's manual approve will use, called with
/// <paramref name="requestedBy"/> as the decider (<see cref="Leave.Approve"/>'s own doc comment:
/// this is the one legitimate self-approval). <see cref="LeaveDay"/> rows are inserted with the
/// leave's FINAL status (Approved when auto-approved, Pending otherwise) - matches the source's
/// own ordering exactly. No balance check and no <c>LeaveBalance</c> row is touched anywhere in
/// this path, auto-approved or not - confirmed absent from the source's own Create; balance
/// sufficiency is exclusively an Approve-time (H16) concern.
/// </para>
/// </summary>
internal static class LeaveCreation
{
    private const string AutoApprovalReason = "اعتماد تلقائي - هذا النوع من الإجازات لا يتطلب موافقة";
    private const string OverlapConstraintName = "IX_leave_days_EmployeeId_LeaveDate";

    public static async Task<Result<Guid>> CreateAsync(
        HrDbContext db, TimeProvider timeProvider, Guid employeeId, int leaveTypeId, DateOnly startDate,
        DateOnly endDate, HalfDay halfDay, string? reason, Guid requestedBy, CancellationToken ct)
    {
        LeaveType? leaveType = await db.LeaveTypes.FindAsync([leaveTypeId], ct);
        if (leaveType is null || !leaveType.IsActive)
        {
            return Result.Failure<Guid>(LookupErrors.LeaveTypeNotFound);
        }

        bool overlaps = await db.Leaves.AnyAsync(l =>
            l.EmployeeId == employeeId
            && (l.Status == LeaveStatus.Pending || l.Status == LeaveStatus.Approved)
            && l.StartDate <= endDate && l.EndDate >= startDate, ct);
        if (overlaps)
        {
            return Result.Failure<Guid>(LeaveErrors.Overlap);
        }

        IReadOnlyDictionary<DateOnly, WorkingDayResult> workingDays = WorkingDayPolicy.Default.ResolveRange(startDate, endDate);
        decimal totalDays = LeaveBalanceCalculator.CalculateTotalDays(startDate, endDate, halfDay, workingDays);

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result<Leave> created = Leave.Create(
            employeeId, leaveTypeId, startDate, endDate, halfDay, totalDays, reason, requestedBy, leaveType.AllowsHalfDay, now);
        if (created.IsFailure)
        {
            return Result.Failure<Guid>(created.Error);
        }

        Leave leave = created.Value!;
        if (!leaveType.RequiresApproval)
        {
            leave.Approve(requestedBy, AutoApprovalReason, now);
        }

        db.Leaves.Add(leave);
        for (DateOnly date = startDate; date <= endDate; date = date.AddDays(1))
        {
            db.LeaveDays.Add(LeaveDay.Create(leave.Id, employeeId, date, leave.Status));
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: "23505", ConstraintName: OverlapConstraintName })
        {
            return Result.Failure<Guid>(LeaveErrors.Overlap);
        }

        return Result.Success(leave.Id);
    }
}
