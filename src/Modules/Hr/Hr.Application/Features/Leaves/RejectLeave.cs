using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Events;
using Hr.Contracts.Leaves;
using Hr.Domain;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

internal sealed class RejectLeaveValidator : AbstractValidator<RejectLeaveRequestCommand>
{
    public RejectLeaveValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty();
    }
}

/// <summary>HR.Leaves.Reject. Same self-check as <see cref="ApproveLeaveHandler"/> - a
/// self-decided rejection makes no more procedural sense than a self-decided approval.
/// <c>Reason</c> is mandatory (<see cref="LeaveRequest.Reject"/>'s own invariant).</summary>
internal sealed class RejectLeaveHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : ICommandHandler<RejectLeaveRequestCommand>
{
    public async Task<Result> HandleAsync(RejectLeaveRequestCommand command, CancellationToken ct = default)
    {
        LeaveRequest? leave = await db.LeaveRequests
            .ApplyScope(currentUser, employeeContext, HrPermissions.Leaves.Reject)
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

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result rejectResult = leave.Reject(actorId, command.Reason, now);
        if (rejectResult.IsFailure)
        {
            return rejectResult;
        }

        db.Outbox().Enqueue(new LeaveRejected(Guid.NewGuid(), now, leave.Id, leave.EmployeeId));

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
