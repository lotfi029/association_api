using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Leaves;
using Hr.Domain;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Leaves;

internal sealed class SetLeaveEntitlementValidator : AbstractValidator<SetLeaveEntitlementCommand>
{
    public SetLeaveEntitlementValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty();
        RuleFor(c => c.Days).GreaterThanOrEqualTo(0);
    }
}

/// <summary>
/// LEAVE-2/C7/C8: rewritten in place (kept the file name rather than deleting it) - was
/// <c>OverrideBalance</c>, which set a <c>LeaveBalance</c> row's <c>EntitledDays</c> for one
/// leave-type/year combination; this is <c>HR.Leaves.SetEntitlement</c>, which sets one
/// <see cref="EmployeeLeaveEntitlement"/> row's <see cref="EmployeeLeaveEntitlement.Days"/> for
/// one employee/year - simpler by construction, since there is only one kind of entitlement now
/// (annual vacation), not one per leave type. Upserts: creates the row if this is the employee's
/// first override for <paramref name="EmployeeId"/>/<paramref name="Year"/>, otherwise updates the
/// existing one.
/// <para>
/// <b>R2 (plan review): explicit self-check, closing the implementation review's H-2 finding
/// before it could be reintroduced.</b> H-2 was: the deleted <c>OverrideLeaveBalance</c> scoped
/// against <c>Employees.View</c> while its endpoint gated on a DIFFERENT permission
/// (<c>Leaves.OverrideBalance</c>), so an actor holding the gate but not <c>Employees.View</c>,
/// with no managed departments, fell into <c>ApplyScope</c>'s self-only branch and could raise
/// their own entitlement. This handler has the identical shape (gated
/// <c>HR.Leaves.SetEntitlement</c>, scoped against <c>Employees.View</c>) - and SEC-2/R1 makes it
/// worse unless guarded explicitly, since self is now ALWAYS in scope through <c>ScopeGuard</c>,
/// not just when the caller happens to have no managed departments. The check below is what
/// actually closes it, not the scope call.
/// </para>
/// </summary>
internal sealed class SetLeaveEntitlementHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : ICommandHandler<SetLeaveEntitlementCommand>
{
    public async Task<Result> HandleAsync(SetLeaveEntitlementCommand command, CancellationToken ct = default)
    {
        if (string.Equals(currentUser.UserId, command.EmployeeId.ToString(), StringComparison.Ordinal))
        {
            return Result.Failure(LeaveErrors.CannotSetOwnEntitlement);
        }

        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return scoped;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        var actorId = Guid.Parse(currentUser.UserId!);

        EmployeeLeaveEntitlement? existing = await db.EmployeeLeaveEntitlements
            .FirstOrDefaultAsync(e => e.EmployeeId == command.EmployeeId && e.Year == command.Year, ct);

        Result result;
        if (existing is null)
        {
            Result<EmployeeLeaveEntitlement> created = EmployeeLeaveEntitlement.Create(
                command.EmployeeId, command.Year, command.Days, command.Reason, actorId, now);
            if (created.IsFailure)
            {
                return created.Error;
            }

            db.EmployeeLeaveEntitlements.Add(created.Value!);
            result = Result.Success();
        }
        else
        {
            result = existing.SetDays(command.Days, command.Reason, actorId, now);
        }

        if (result.IsFailure)
        {
            return result;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
