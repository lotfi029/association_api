using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Leaves;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

internal sealed class RequestLeaveValidator : AbstractValidator<RequestLeaveCommand>
{
    public RequestLeaveValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.LeaveTypeId).GreaterThan(0);
        RuleFor(c => c.EndDate).GreaterThanOrEqualTo(c => c.StartDate);
        RuleFor(c => c.HalfDay).Must(h => Enum.TryParse<HalfDay>(h, out _)).WithMessage("HalfDay must be a valid value.");
        RuleFor(c => c.Reason).MaximumLength(1000);
    }
}

/// <summary>HR.Leaves.Request. Self-only (FR-LVE-002) - matches the source's real
/// `RequestLeaveHandler` exactly: nothing else in the stack stops this command from naming
/// someone else, this equality check is the only thing that does. Delegates the actual creation to
/// <see cref="LeaveCreation.CreateAsync"/>, shared with <see cref="CreateLeaveForEmployeeHandler"/>.</summary>
internal sealed class RequestLeaveHandler(HrDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<RequestLeaveCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(RequestLeaveCommand command, CancellationToken ct = default)
    {
        var actorId = Guid.Parse(currentUser.UserId!);
        if (command.EmployeeId != actorId)
        {
            return Result.Failure<Guid>(LeaveErrors.RequestOwnOnly);
        }

        HalfDay halfDay = Enum.Parse<HalfDay>(command.HalfDay);
        return await LeaveCreation.CreateAsync(
            db, timeProvider, command.EmployeeId, command.LeaveTypeId, command.StartDate, command.EndDate,
            halfDay, command.Reason, actorId, ct);
    }
}
