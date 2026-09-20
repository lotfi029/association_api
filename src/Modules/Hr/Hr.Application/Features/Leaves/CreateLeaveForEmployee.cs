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
        RuleFor(c => c.LeaveTypeId).GreaterThan(0);
        RuleFor(c => c.EndDate).GreaterThanOrEqualTo(c => c.StartDate);
        RuleFor(c => c.HalfDay).Must(h => Enum.TryParse<HalfDay>(h, out _)).WithMessage("HalfDay must be a valid value.");
        RuleFor(c => c.Reason).MaximumLength(1000);
    }
}

/// <summary>HR.Leaves.Create. No self/scope check - matches the source's real
/// `CreateLeaveForEmployeeHandler` exactly: `HR.Leaves.Create` is HR/Admin-only per the seeded
/// role claims, and neither role is ever scope-limited, the same reasoning H11's
/// `CreateEmployeeHandler` already follows for its own Create. Delegates to the same
/// <see cref="LeaveCreation.CreateAsync"/> <see cref="RequestLeaveHandler"/> uses.
/// <para>
/// AMS0002-exempt (SEC-2/B2, temporary) - same reasoning as <c>RequestLeaveHandler</c>'s own
/// pragma: this file is deleted and rebuilt by LEAVE-2, not redesigned here. Not one of the
/// session's permanent suppressions.
/// </para>
/// </summary>
#pragma warning disable AMS0002
internal sealed class CreateLeaveForEmployeeHandler(HrDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateLeaveForEmployeeCommand, Guid>
{
    public Task<Result<Guid>> HandleAsync(CreateLeaveForEmployeeCommand command, CancellationToken ct = default)
    {
        var actorId = Guid.Parse(currentUser.UserId!);
        HalfDay halfDay = Enum.Parse<HalfDay>(command.HalfDay);
        return LeaveCreation.CreateAsync(
            db, timeProvider, command.EmployeeId, command.LeaveTypeId, command.StartDate, command.EndDate,
            halfDay, command.Reason, actorId, ct);
    }
}
#pragma warning restore AMS0002
