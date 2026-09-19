using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Leaves;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

internal sealed class RecalculateLeaveBalanceValidator : AbstractValidator<RecalculateLeaveBalanceCommand>
{
    public RecalculateLeaveBalanceValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.LeaveTypeId).GreaterThan(0);
        RuleFor(c => c.Year).GreaterThan((short)2000);
    }
}

/// <summary>
/// HR.Leaves.OverrideBalance. No WBF equivalent exists for this either - confirmed absent by a
/// dedicated research pass: the closest thing, `CheckUsedDaysAsync`, is read-only and was only
/// ever called from a developer CLI tool, never a real feature. An admin "fix drift" action - a
/// manual trigger for the same self-healing recompute H16 already wired into Approve/Cancel
/// (<see cref="LeaveBalanceRefresh.RefreshUsedDaysAsync"/>), scoped to <c>UsedDays</c> only; it
/// never touches <c>EntitledDays</c>. Scoped like <see cref="OverrideLeaveBalanceHandler"/> (a
/// deliberate, documented extension of that same choice, not a source citation).
/// </summary>
internal sealed class RecalculateLeaveBalanceHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : ICommandHandler<RecalculateLeaveBalanceCommand>
{
    public async Task<Result> HandleAsync(RecalculateLeaveBalanceCommand command, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return scoped;
        }

        await LeaveBalanceRefresh.RefreshUsedDaysAsync(db, command.EmployeeId, command.LeaveTypeId, command.Year, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
