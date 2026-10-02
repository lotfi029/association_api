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

internal sealed class CancelLeaveValidator : AbstractValidator<CancelLeaveRequestCommand>
{
    public CancelLeaveValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>
/// HR.Leaves.Cancel. Branches on ownership BEFORE anything else, matching the deleted domain's
/// own <c>CancelLeaveHandler</c> exactly - this is not one scoped query with two status rules, it
/// is two genuinely different authorization paths:
/// <list type="bullet">
/// <item><b>Own request</b>: no <c>ApplyScope</c> call at all (it would wrongly exclude a
/// legitimate self-cancel via its own "excluding themselves" clause) - only
/// <c>Status == Pending</c> is allowed.</item>
/// <item><b>Someone else's request</b>: needs <c>HR.Leaves.Approve</c> and must be in scope
/// (org-wide, or a manager whose department includes the employee) via <c>ApplyScope</c> against
/// <c>HR.Leaves.Approve</c> (RV1/HR-H3: was <c>HR.Leaves.Cancel</c>, which every employee holds) - out of
/// scope resolves to <see cref="LeaveErrors.NotFound"/>, same masking convention as every other
/// scoped read. Only <c>Status == Approved</c> is allowed, and only when it has not yet started.</item>
/// </list>
/// <para>
/// C10, FIX-8: "already started" is evaluated in Egypt local time, not UTC, via the shared
/// <see cref="LeaveCalendar"/> - a plain <c>DateOnly.FromDateTime(GetUtcNow().UtcDateTime)</c>
/// comparison against a local calendar <c>StartDate</c> has a 2-3 hour window each night where a
/// request that has already started locally could still be cancelled. Matters most for an hourly
/// permission, where the timing is the whole point. FIX-8 pulled the Egypt-local conversion out of
/// this handler into <see cref="LeaveCalendar"/> so <see cref="GetLeaveSummaryHandler"/>/
/// <see cref="GetEmployeeLeaveBalancesHandler"/>, which used to derive their own <c>today</c> from
/// plain UTC, now agree with this handler on what day it is.
/// </para>
/// </summary>
internal sealed class CancelLeaveHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : ICommandHandler<CancelLeaveRequestCommand>
{
    public async Task<Result> HandleAsync(CancelLeaveRequestCommand command, CancellationToken ct = default)
    {
        LeaveRequest? leave = await db.LeaveRequests.FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (leave is null)
        {
            return Result.Failure(LeaveErrors.NotFound);
        }

        var actorId = Guid.Parse(currentUser.UserId!);
        DateTimeOffset now = timeProvider.GetUtcNow();
        DateOnly todayLocal = LeaveCalendar.ToLocalDate(now);

        if (leave.EmployeeId == actorId)
        {
            if (leave.Status != LeaveRequestStatus.Pending)
            {
                return Result.Failure(LeaveErrors.CancelOwnPendingOnly);
            }
        }
        else
        {
            // RV1 (HR-H3): cancelling someone else's request is an approver's act. The Employee role
            // holds HR.Leaves.Cancel for its own Pending requests, so scoping on Cancel made this
            // branch org-wide for every employee. No Approve = the same 404 as out of scope.
            bool inScope = currentUser.HasPermission(HrPermissions.Leaves.Approve)
                && await db.LeaveRequests
                    .ApplyScope(currentUser, employeeContext, HrPermissions.Leaves.Approve)
                    .AnyAsync(l => l.Id == leave.Id, ct);
            if (!inScope)
            {
                return Result.Failure(LeaveErrors.NotFound);
            }

            if (leave.Status != LeaveRequestStatus.Approved)
            {
                return Result.Failure(LeaveErrors.CancelApprovedOnly);
            }

            if (leave.StartDate <= todayLocal)
            {
                return Result.Failure(LeaveErrors.AlreadyStarted);
            }
        }

        Result cancelResult = leave.Cancel(actorId, command.Reason, now);
        if (cancelResult.IsFailure)
        {
            return cancelResult;
        }

        db.Outbox().Enqueue(new LeaveCancelled(Guid.NewGuid(), now, leave.Id, leave.EmployeeId));

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
