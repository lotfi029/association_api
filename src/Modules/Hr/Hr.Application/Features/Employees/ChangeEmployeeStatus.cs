using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using IntegrationEvents = Hr.Contracts.Events;

namespace Hr.Application.Features.Employees;

internal sealed class ChangeEmployeeStatusValidator : AbstractValidator<ChangeEmployeeStatusCommand>
{
    public ChangeEmployeeStatusValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NewStatus).Must(s => EnumInput.TryParseDefined<EmploymentStatus>(s, out _))
            .WithMessage("NewStatus must be a valid employment status.");
    }
}

/// <summary>
/// HR.Employees.ChangeStatus. Scoped via <c>ScopeGuard</c> against <c>HR.Employees.View</c> -
/// matches the source's own real `ChangeStatusAsync` exactly. A transition away from Active
/// checked against G1 (<c>AccessRails.WouldRemainHeldWithoutEmployeeAsync</c>) BEFORE the mutation
/// - stripping system access from the last enabled holder of <c>Identity.Roles.AssignPermissions</c>
/// would lock the organization out of ever granting it again, the same rail H4/H5's role/
/// permission removal paths already enforce. Before it, <c>PrivilegeGuard</c>: the status of a
/// more-privileged person is not the actor's to change.
/// <para>
/// <b>SEC-2/R1: also blocks acting on one's own id, unconditionally.</b> Not a source-ported
/// check - a plain self-lockout guard, the same shape and the same reason as
/// <see cref="RevokeEmployeeAccessHandler"/>'s: a transition away from Active clears
/// <see cref="Employee.HasSystemAccess"/> exactly the way an explicit revoke does
/// (<see cref="Employee.ChangeStatus"/>), and R1's fix to <c>ScopeGuard</c> makes a caller's own
/// id always pass the scope check, so nothing else would stop it. There is no legitimate reason
/// for this admin/HR-gated command to act on the caller's own record in the first place.
/// </para>
/// <para>
/// <see cref="Employee.ChangeStatus"/> returns the event(s) it caused for THIS handler to enqueue
/// via <see cref="IDomainEventQueue"/> (H1's own design note - <c>Employee</c> cannot use
/// <c>Entity.AddDomainEvent</c>, single inheritance already claims that slot for
/// <c>IdentityUser&lt;Guid&gt;</c>). <see cref="SecurityStampInvalidationHandlers"/> in this same
/// session's own file is what actually consumes them - built together, not sequentially, since
/// one without the other ships a mechanism that never runs.
/// </para>
/// </summary>
internal sealed class ChangeEmployeeStatusHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, IDomainEventQueue eventQueue, TimeProvider timeProvider,
    IPermissionRegistry registry, IEffectivePermissionService permissions)
    : ICommandHandler<ChangeEmployeeStatusCommand>
{
    public async Task<Result> HandleAsync(ChangeEmployeeStatusCommand command, CancellationToken ct = default)
    {
        if (string.Equals(currentUser.UserId, command.Id.ToString(), StringComparison.Ordinal))
        {
            return Result.Failure(EmployeeErrors.CannotChangeOwnStatus);
        }

        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.Id, ct);
        if (scoped.IsFailure)
        {
            return scoped;
        }

        Employee? employee = await db.Users.FirstOrDefaultAsync(e => e.Id == command.Id, ct);
        if (employee is null)
        {
            return Result.Failure(EmployeeErrors.NotFound);
        }

        Result withinActor = await PrivilegeGuard.EnsureTargetWithinActorAsync(permissions, currentUser, command.Id, ct);
        if (withinActor.IsFailure)
        {
            return withinActor;
        }

        _ = EnumInput.TryParseDefined(command.NewStatus, out EmploymentStatus newStatus); // RV1 (HR-M4): the validator already rejected an undefined value

        if (newStatus != EmploymentStatus.Active)
        {
            bool stillHeld = await AccessRails.WouldRemainHeldWithoutEmployeeAsync(
                db, IdentityPermissions.Roles.AssignPermissions, registry, command.Id, timeProvider, ct);
            if (!stillHeld)
            {
                return Result.Failure(EmployeeErrors.LastAssignPermissionsHolder);
            }
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result<IReadOnlyList<IDomainEvent>> changeResult = employee.ChangeStatus(newStatus, now, command.TerminationDate);
        if (changeResult.IsFailure)
        {
            return Result.Failure(changeResult.Error);
        }

        foreach (IDomainEvent domainEvent in changeResult.Value!)
        {
            eventQueue.Enqueue(domainEvent);
        }

        // RV6 (HR-L1): the lifecycle integration event, same transaction.
        db.Outbox().Enqueue(new IntegrationEvents.EmployeeStatusChanged(Guid.NewGuid(), now, employee.Id, newStatus.ToString()));

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
