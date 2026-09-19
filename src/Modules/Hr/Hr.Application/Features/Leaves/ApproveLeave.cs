using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Events;
using Hr.Contracts.Leaves;
using Hr.Domain;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

internal sealed class ApproveLeaveValidator : AbstractValidator<ApproveLeaveCommand>
{
    public ApproveLeaveValidator() => RuleFor(c => c.LeaveId).NotEmpty();
}

/// <summary>
/// HR.Leaves.Approve. Ordering matches the source's real `LeaveApprovalService.ApproveAsync`
/// exactly, confirmed line-for-line by a dedicated research pass: scoped fetch (out-of-scope or
/// nonexistent both resolve to <see cref="LeaveErrors.NotFound"/>) -&gt; FR-LVE-004 self-check,
/// unconditional regardless of scope outcome (an org-wide approver is not excluded by
/// <c>ApplyScope</c>'s self-exclusion clause the way a scope-limited manager already is) -&gt;
/// not-Pending check BEFORE the balance query (the source's own found-live correction: checking
/// order the other way round makes a double-approve surface a misleading
/// <see cref="LeaveErrors.BalanceExceeded"/> instead of <see cref="LeaveErrors.NotPending"/>,
/// since the balance sum would count the leave's own already-Approved days as "already used") -&gt;
/// balance sufficiency, `HR.Leaves.OverrideBalance` required to approve over it -&gt; the actual
/// <see cref="Leave.Approve"/> call -&gt; <see cref="LeaveDay"/> sync -&gt; balance recompute for
/// every year the leave touches -&gt; the <see cref="LeaveApproved"/> integration event.
/// <para>
/// No attendance re-evaluation - the source's own N2/Phase-7.7 step, out of scope here (no
/// attendance module exists in this port).
/// </para>
/// </summary>
internal sealed class ApproveLeaveHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : ICommandHandler<ApproveLeaveCommand>
{
    public async Task<Result> HandleAsync(ApproveLeaveCommand command, CancellationToken ct = default)
    {
        Leave? leave = await db.Leaves
            .ApplyScope(currentUser, employeeContext, HrPermissions.Leaves.Approve)
            .FirstOrDefaultAsync(l => l.Id == command.LeaveId, ct);
        if (leave is null)
        {
            return Result.Failure(LeaveErrors.NotFound);
        }

        var actorId = Guid.Parse(currentUser.UserId!);
        if (leave.EmployeeId == actorId)
        {
            return Result.Failure(LeaveErrors.SelfApprovalNotAllowed);
        }

        if (leave.Status != LeaveStatus.Pending)
        {
            return Result.Failure(LeaveErrors.NotPending);
        }

        LeaveType leaveType = (await db.LeaveTypes.FindAsync([leave.LeaveTypeId], ct))!;
        decimal overage = await LeaveBalanceRefresh.GetOverageAsync(db, leave, leaveType, ct);
        bool overridden = overage > 0m;
        if (overridden && !currentUser.HasPermission(HrPermissions.Leaves.OverrideBalance))
        {
            return Result.Failure(LeaveErrors.BalanceExceeded);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result approveResult = leave.Approve(actorId, null, now);
        if (approveResult.IsFailure)
        {
            return approveResult;
        }

        if (overridden)
        {
            leave.MarkBalanceOverridden();
        }

        await SyncLeaveDaysAsync(db, leave.Id, LeaveStatus.Approved, ct);

        // The status change must be committed before the recompute below queries for it - Refresh
        // sums Approved leaves back from the database, and EF does not auto-flush a pending change
        // before running a new LINQ query against the same table. Matches the source's own real
        // two-phase-save shape exactly (confirmed by research, not a stylistic deviation) - both
        // saves join the same ambient transaction `DomainEventDispatchDecorator` already opened,
        // so this is still one atomic unit, not two.
        await db.SaveChangesAsync(ct);

        for (int year = leave.StartDate.Year; year <= leave.EndDate.Year; year++)
        {
            await LeaveBalanceRefresh.RefreshUsedDaysAsync(db, leave.EmployeeId, leave.LeaveTypeId, (short)year, ct);
        }

        db.Outbox().Enqueue(new LeaveApproved(Guid.NewGuid(), now, leave.Id, leave.EmployeeId, overridden ? overage : null));

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    internal static async Task SyncLeaveDaysAsync(HrDbContext db, Guid leaveId, LeaveStatus status, CancellationToken ct)
    {
        List<LeaveDay> days = await db.LeaveDays.Where(d => d.LeaveId == leaveId).ToListAsync(ct);
        foreach (LeaveDay day in days)
        {
            day.SetStatus(status);
        }
    }
}
