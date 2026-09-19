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

internal sealed class RejectLeaveValidator : AbstractValidator<RejectLeaveCommand>
{
    public RejectLeaveValidator()
    {
        RuleFor(c => c.LeaveId).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(1000);
    }
}

/// <summary>HR.Leaves.Reject. Same shape as <see cref="ApproveLeaveHandler"/> minus the balance
/// integration - matches the source's own reasoning exactly: <c>Leave.Reject</c> only transitions
/// FROM Pending, and a Pending leave never contributed to <c>LeaveBalance.UsedDays</c> in the first
/// place, so no recompute is needed here.</summary>
internal sealed class RejectLeaveHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : ICommandHandler<RejectLeaveCommand>
{
    public async Task<Result> HandleAsync(RejectLeaveCommand command, CancellationToken ct = default)
    {
        Leave? leave = await db.Leaves
            .ApplyScope(currentUser, employeeContext, HrPermissions.Leaves.Reject)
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

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result rejectResult = leave.Reject(actorId, command.Reason, now);
        if (rejectResult.IsFailure)
        {
            return rejectResult;
        }

        await ApproveLeaveHandler.SyncLeaveDaysAsync(db, leave.Id, LeaveStatus.Rejected, ct);

        db.Outbox().Enqueue(new LeaveRejected(Guid.NewGuid(), now, leave.Id, leave.EmployeeId));

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
