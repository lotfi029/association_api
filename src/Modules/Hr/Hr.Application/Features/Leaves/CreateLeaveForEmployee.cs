using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Leaves;
using Hr.Domain.Enums;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

internal sealed class CreateLeaveForEmployeeValidator : AbstractValidator<CreateLeaveForEmployeeCommand>
{
    /// <summary>RV6 (HR-L4): the longest request, in days (a leap year).</summary>
    private const int MaxSpanDays = 366;

    public CreateLeaveForEmployeeValidator()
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
/// HR.Leaves.Create. <b>FIX-6: now scope-checked via <c>ScopeGuard.EnsureInScopeAsync</c>,
/// reversing the earlier "no self/scope check - HR.Leaves.Create is HR/Admin-only, neither role is
/// ever scope-limited" reasoning.</b> That reasoning was a fact about the SEED, not an invariant:
/// <c>PUT /api/roles/{roleId}/permissions</c> and the per-employee permission-override endpoints
/// exist precisely so an administrator can move this permission onto a department-manager role, or
/// grant it to one person, at any time after deployment. Once that happens, the holder could
/// create a leave request for any employee in the association with no scope check stopping them -
/// while every other leave handler in this module scopes, and <c>OverrideLeaveBalance</c> carries
/// its own explicit self-check. The check here holds regardless of who ends up holding
/// <c>HR.Leaves.Create</c>, not because of who holds it today.
/// <para>
/// <b>Self-check decision: an HR/Admin user creating their own leave through this path is NOT
/// refused.</b> This is not an escalation - <see cref="Domain.LeaveRequest"/> is always created
/// <c>Pending</c> (confirmed: its constructor sets <c>Status = LeaveRequestStatus.Pending</c>
/// unconditionally, and its own doc comment states "there is no auto-approval concept in the
/// rebuilt domain" - LEAVE-2 deleted the FR-LVE-003 auto-approval path this handler's ancestor
/// once had), and <see cref="ApproveLeaveHandler"/> unconditionally refuses self-approval
/// (<c>LeaveErrors.SelfApprovalNotAllowed</c>, checked before the Pending/policy checks, regardless
/// of scope outcome) - so an HR user who creates their own request still needs someone else to
/// approve it. Refusing self-creation here would break the legitimate single-HR-administrator case
/// (no second HR user to create the request on their behalf) for no corresponding security gain.
/// </para>
/// Delegates to the same <see cref="LeaveRequestCreation.CreateAsync"/> <see cref="RequestLeaveHandler"/>
/// uses.
/// </summary>
internal sealed class CreateLeaveForEmployeeHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : ICommandHandler<CreateLeaveForEmployeeCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateLeaveForEmployeeCommand command, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return Result.Failure<Guid>(scoped.Error);
        }

        var actorId = Guid.Parse(currentUser.UserId!);
        _ = EnumInput.TryParseDefined(command.Kind, out LeaveKind kind); // RV1 (HR-M4): the validator already rejected an undefined value
        return await LeaveRequestCreation.CreateAsync(
            db, timeProvider, command.EmployeeId, kind, command.StartDate, command.EndDate,
            command.StartTime, command.EndTime, command.Reason, actorId, ct);
    }
}
