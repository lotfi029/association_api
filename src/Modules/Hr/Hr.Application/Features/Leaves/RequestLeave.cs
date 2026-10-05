using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Leaves;
using Hr.Domain;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

internal sealed class RequestLeaveValidator : AbstractValidator<RequestLeaveCommand>
{
    /// <summary>RV6 (HR-L4): the longest request, in days (a leap year).</summary>
    private const int MaxSpanDays = 366;

    public RequestLeaveValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.Kind).Must(k => EnumInput.TryParseDefined<LeaveKind>(k, out _)).WithMessage("Kind must be a valid leave kind.");
        RuleFor(c => c.Reason).MaximumLength(1000);
        // RV6 (HR-L4): real dates and a bounded span - an unpaid request over 9,999 days overflowed Days numeric(5,1)
        // (22003, a 500), and default(DateOnly) was accepted. (End before start stays the domain's 400.)
        RuleFor(c => c.StartDate).NotEqual(default(DateOnly)).WithMessage("تاريخ البداية مطلوب.");
        RuleFor(c => c).Must(c => c.EndDate.DayNumber - c.StartDate.DayNumber < MaxSpanDays)
            .WithName("EndDate").WithMessage("مدة الإجازة لا تتجاوز 366 يومًا.");
    }
}

/// <summary>
/// HR.Leaves.Request. Self-only - matches the deleted domain's own <c>RequestLeaveHandler</c>
/// exactly: nothing else in the stack stops this command from naming someone else, this equality
/// check is the only thing that does. Delegates the actual creation to
/// <see cref="LeaveRequestCreation.CreateAsync"/>, shared with
/// <see cref="CreateLeaveForEmployeeHandler"/>.
/// <para>
/// <b>Also calls <c>ScopeGuard</c>, even though the self-check above already guarantees
/// self.</b> Not redundant in cost - R1's self-in-scope fix short-circuits
/// <c>ScopeGuard.EnsureInScopeAsync</c> to a pure in-memory comparison with no query at all when
/// the id is the caller's own, so this is a zero-cost call, not an extra round trip. Kept so
/// AMS0002's rule (b) sees a real, working gate here instead of a suppression, and so this
/// handler stays protected if the self-check above is ever weakened by a future edit.
/// </para>
/// </summary>
internal sealed class RequestLeaveHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : ICommandHandler<RequestLeaveCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(RequestLeaveCommand command, CancellationToken ct = default)
    {
        var actorId = Guid.Parse(currentUser.UserId!);
        if (command.EmployeeId != actorId)
        {
            return Result.Failure<Guid>(LeaveErrors.RequestOwnOnly);
        }

        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return Result.Failure<Guid>(scoped.Error);
        }

        _ = EnumInput.TryParseDefined(command.Kind, out LeaveKind kind); // RV1 (HR-M4): the validator already rejected an undefined value
        return await LeaveRequestCreation.CreateAsync(
            db, timeProvider, command.EmployeeId, kind, command.StartDate, command.EndDate,
            command.StartTime, command.EndTime, command.Reason, actorId, ct);
    }
}
