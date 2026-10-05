using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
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

internal sealed class ApproveLeaveValidator : AbstractValidator<ApproveLeaveRequestCommand>
{
    public ApproveLeaveValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>
/// HR.Leaves.Approve. Ordering matches the deleted domain's own <c>ApproveLeaveHandler</c>:
/// scoped fetch (out-of-scope or nonexistent both resolve to <see cref="LeaveErrors.NotFound"/>)
/// -&gt; FR-LVE-004-equivalent self-check, unconditional regardless of scope outcome (an org-wide
/// approver is not excluded by <c>ApplyScope</c>'s self-exclusion clause the way a scope-limited
/// manager already is) -&gt; not-Pending check BEFORE the policy re-check (a double-approve must
/// surface <see cref="LeaveErrors.NotPending"/>, not a misleading policy error) -&gt; C5's
/// unconditional policy re-check (<see cref="LeavePolicyValidation"/>) -&gt; the actual
/// <see cref="LeaveRequest.Approve"/> call -&gt; the <see cref="LeaveApproved"/> integration event.
/// <para>
/// No approve-over-budget escape hatch - unlike the deleted domain's <c>OverrideBalance</c>-gated
/// approve path, this re-check is unconditional. A request that passed at submission time but no
/// longer fits (the entitlement was lowered, or the monthly cap was tightened, or other requests
/// were approved in between) is rejected here, in full, with no way to force it through.
/// </para>
/// </summary>
internal sealed class ApproveLeaveHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : ICommandHandler<ApproveLeaveRequestCommand>
{
    public async Task<Result> HandleAsync(ApproveLeaveRequestCommand command, CancellationToken ct = default)
    {
        LeaveRequest? leave = await db.LeaveRequests
            .ApplyScope(currentUser, employeeContext, HrPermissions.Leaves.Approve)
            .FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (leave is null)
        {
            return Result.Failure(LeaveErrors.NotFound);
        }

        var actorId = Guid.Parse(currentUser.UserId!);
        if (leave.EmployeeId == actorId)
        {
            return Result.Failure(LeaveErrors.SelfApprovalNotAllowed);
        }

        if (leave.Status != LeaveRequestStatus.Pending)
        {
            return Result.Failure(LeaveErrors.NotPending);
        }

        // RV1 (HR-M1): serialise approvals for this employee before the cap re-check, so two
        // concurrent approvals cannot both pass caps that sum only Approved rows.
        await AdvisoryLock.AcquireXactAsync(db, [LeaveEmployeeLock.KeyFor(leave.EmployeeId)], ct);

        Result policyResult = leave.Kind switch
        {
            LeaveKind.HourlyPermission => await LeavePolicyValidation.ValidateHourlyAsync(db, leave.EmployeeId, leave.StartDate, leave.Hours, ct),
            LeaveKind.AnnualVacation => await LeavePolicyValidation.ValidateAnnualAsync(db, leave.EmployeeId, leave.StartDate, leave.Days, ct),
            _ => Result.Success(),
        };
        if (policyResult.IsFailure)
        {
            return policyResult;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result approveResult = leave.Approve(actorId, now);
        if (approveResult.IsFailure)
        {
            return approveResult;
        }

        db.Outbox().Enqueue(new LeaveApproved(Guid.NewGuid(), now, leave.Id, leave.EmployeeId));

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
