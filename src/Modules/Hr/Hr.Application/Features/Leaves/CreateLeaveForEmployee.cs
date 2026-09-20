using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Leaves;
using Hr.Domain.Enums;
using Hr.Infrastructure;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

internal sealed class CreateLeaveForEmployeeValidator : AbstractValidator<CreateLeaveForEmployeeCommand>
{
    public CreateLeaveForEmployeeValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.Kind).Must(k => Enum.TryParse<LeaveKind>(k, out _)).WithMessage("Kind must be a valid leave kind.");
        RuleFor(c => c.Reason).MaximumLength(1000);
    }
}

/// <summary>
/// HR.Leaves.Create. No self/scope check - matches the deleted domain's own
/// <c>CreateLeaveForEmployeeHandler</c> exactly: <c>HR.Leaves.Create</c> is HR/Admin-only per the
/// seeded role claims, and neither role is ever scope-limited, the same reasoning H11's
/// <c>CreateEmployeeHandler</c> already follows for its own Create (that handler's exact
/// AMS0002-exempt shape: no existing scope question until a row exists to narrow against, and
/// here, no role that can call this is ever scope-limited to begin with). Delegates to the same
/// <see cref="LeaveRequestCreation.CreateAsync"/> <see cref="RequestLeaveHandler"/> uses.
/// </summary>
#pragma warning disable AMS0002
internal sealed class CreateLeaveForEmployeeHandler(HrDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateLeaveForEmployeeCommand, Guid>
{
    public Task<Result<Guid>> HandleAsync(CreateLeaveForEmployeeCommand command, CancellationToken ct = default)
    {
        var actorId = Guid.Parse(currentUser.UserId!);
        LeaveKind kind = Enum.Parse<LeaveKind>(command.Kind);
        return LeaveRequestCreation.CreateAsync(
            db, timeProvider, command.EmployeeId, kind, command.StartDate, command.EndDate,
            command.StartTime, command.EndTime, command.Reason, actorId, ct);
    }
}
#pragma warning restore AMS0002
