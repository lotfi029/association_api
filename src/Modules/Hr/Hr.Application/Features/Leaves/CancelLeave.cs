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

internal sealed class CancelLeaveValidator : AbstractValidator<CancelLeaveCommand>
{
    public CancelLeaveValidator() => RuleFor(c => c.LeaveId).NotEmpty();
}

/// <summary>
/// HR.Leaves.Cancel. FR-LVE-005: branches on ownership BEFORE anything else, matching the source's
/// real `CancelAsync` exactly (confirmed line-for-line by a dedicated research pass) - this is not
/// one scoped query with two status rules, it is two genuinely different authorization paths:
/// <list type="bullet">
/// <item><b>Own leave</b>: no <c>ApplyScope</c> call at all (it would wrongly exclude a legitimate
/// self-cancel via its own "excluding themselves" clause) - only <c>Status == Pending</c> is
/// allowed.</item>
/// <item><b>Someone else's leave</b>: must be in scope (org-wide, or a manager whose department
/// includes the employee) via <c>ApplyScope</c> against <c>HR.Leaves.Cancel</c> itself - out of
/// scope resolves to <see cref="LeaveErrors.NotFound"/>, same masking convention as every other
/// scoped read. Only <c>Status == Approved</c> is allowed, and only when it has not yet started -
/// <c>StartDate &lt;= today</c> already counts as started and is blocked (not just today-exclusive
/// - matches the source's own cutoff exactly), pointing the caller at attendance correction
/// instead (out of scope here, no attendance module in this port).</item>
/// </list>
/// </summary>
internal sealed class CancelLeaveHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : ICommandHandler<CancelLeaveCommand>
{
    public async Task<Result> HandleAsync(CancelLeaveCommand command, CancellationToken ct = default)
    {
        Leave? leave = await db.Leaves.FirstOrDefaultAsync(l => l.Id == command.LeaveId, ct);
        if (leave is null)
        {
            return Result.Failure(LeaveErrors.NotFound);
        }

        var actorId = Guid.Parse(currentUser.UserId!);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        if (leave.EmployeeId == actorId)
        {
            if (leave.Status != LeaveStatus.Pending)
            {
                return Result.Failure(LeaveErrors.CancelOwnPendingOnly);
            }
        }
        else
        {
            bool inScope = await db.Leaves
                .ApplyScope(currentUser, employeeContext, HrPermissions.Leaves.Cancel)
                .AnyAsync(l => l.Id == leave.Id, ct);
            if (!inScope)
            {
                return Result.Failure(LeaveErrors.NotFound);
            }

            if (leave.Status != LeaveStatus.Approved)
            {
                return Result.Failure(LeaveErrors.CancelApprovedOnly);
            }

            if (leave.StartDate <= today)
            {
                return Result.Failure(LeaveErrors.AlreadyStarted);
            }
        }

        bool wasApproved = leave.Status == LeaveStatus.Approved;

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result cancelResult = leave.Cancel(actorId, command.Reason, now);
        if (cancelResult.IsFailure)
        {
            return cancelResult;
        }

        await ApproveLeaveHandler.SyncLeaveDaysAsync(db, leave.Id, LeaveStatus.Cancelled, ct);

        if (wasApproved)
        {
            // Same two-phase-save requirement as ApproveLeaveHandler - the recompute must see this
            // leave's status change already committed, since it queries Approved leaves back from
            // the database rather than reading the tracked in-memory instance.
            await db.SaveChangesAsync(ct);

            for (int year = leave.StartDate.Year; year <= leave.EndDate.Year; year++)
            {
                await LeaveBalanceRefresh.RefreshUsedDaysAsync(db, leave.EmployeeId, leave.LeaveTypeId, (short)year, ct);
            }
        }

        db.Outbox().Enqueue(new LeaveCancelled(Guid.NewGuid(), now, leave.Id, leave.EmployeeId));

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
