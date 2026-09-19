using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Leaves;
using Hr.Domain;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

internal sealed class OverrideLeaveBalanceValidator : AbstractValidator<OverrideLeaveBalanceCommand>
{
    public OverrideLeaveBalanceValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.LeaveTypeId).GreaterThan(0);
        RuleFor(c => c.Year).GreaterThan((short)2000);
        RuleFor(c => c.NewEntitledDays).GreaterThanOrEqualTo(0);
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(500);
    }
}

/// <summary>
/// HR.Leaves.OverrideBalance. No WBF equivalent exists for this action at all - confirmed absent
/// by a dedicated research pass, so nothing here is a port; a genuine, standing entitlement
/// correction, distinct from H16's per-leave <see cref="Leave.MarkBalanceOverridden"/> flag.
/// Scoped like <see cref="GetEmployeeLeaveBalancesHandler"/> (against <c>HR.Employees.View</c>,
/// via <see cref="ScopeGuard"/> since this is a write that needs a tracked fetch) - a deliberate,
/// documented extension of that same scoping choice to this new feature, not a source citation.
/// <para>
/// Creates the row if none exists yet, using the command's <c>NewEntitledDays</c> as the initial
/// entitlement - <see cref="LeaveBalance.Create"/>'s own existing invariant (entitlement must be
/// positive) still applies to a brand-new row; an existing row can be overridden down to exactly
/// zero via <see cref="LeaveBalance.SetEntitledDays"/> (a deliberate asymmetry: bootstrapping a
/// row at zero would be indistinguishable from "this type has no row because it's unlimited," but
/// explicitly zeroing an employee's already-tracked balance is a real, intentional admin action).
/// </para>
/// </summary>
internal sealed class OverrideLeaveBalanceHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : ICommandHandler<OverrideLeaveBalanceCommand>
{
    public async Task<Result> HandleAsync(OverrideLeaveBalanceCommand command, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return scoped;
        }

        LeaveBalance? balance = await db.LeaveBalances.FindAsync([command.EmployeeId, command.LeaveTypeId, command.Year], ct);

        Result setResult;
        if (balance is null)
        {
            Result<LeaveBalance> created = LeaveBalance.Create(command.EmployeeId, command.LeaveTypeId, command.Year, command.NewEntitledDays);
            if (created.IsFailure)
            {
                return created;
            }

            balance = created.Value!;
            db.LeaveBalances.Add(balance);
        }

        setResult = balance.SetEntitledDays(command.NewEntitledDays, command.Reason);
        if (setResult.IsFailure)
        {
            return setResult;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
