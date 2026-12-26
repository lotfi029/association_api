using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using IntegrationEvents = Hr.Contracts.Events;

namespace Hr.Application.Features.Employees;

internal sealed class RevokeEmployeeAccessValidator : AbstractValidator<RevokeEmployeeAccessCommand>
{
    public RevokeEmployeeAccessValidator() => RuleFor(c => c.EmployeeId).NotEmpty();
}

/// <summary>
/// HR.Employees.RevokeAccess. FR-ACT-002. Guarded by G1
/// (<see cref="AccessRails.WouldRemainHeldWithoutEmployeeAsync"/>) - cannot revoke the last enabled
/// holder of <c>Identity.Roles.AssignPermissions</c>, matching the source's own guard exactly.
/// SEC-2/B1: now scope-checked via <c>ScopeGuard</c>, like every other employee-targeted command.
/// Then <c>PrivilegeGuard</c>: never on a more-privileged person.
/// SEC-2/R1: also blocks acting on one's own id outright - not a G5 self-modification check (this
/// is not an escalation), a plain self-lockout guard: R1's fix to <c>ScopeGuard</c> makes a
/// caller's own id always pass the scope check, so nothing else would stop an admin revoking their
/// own access. <see cref="Employee.RevokeAccess"/>'s own <c>EmployeeAccessRevoked</c> event is
/// <c>IStampInvalidatingEvent</c>, and <see cref="EmployeeAccessRevokedStampHandler"/> bumps the
/// security stamp, which SEC-1/A2's per-request revalidation now actually reads - so the access
/// token stops working within one request, not up to 15 minutes later. SEC-1/A3: also revokes
/// every active refresh token explicitly, rather than leaving it to the stamp-snapshot mismatch
/// the next refresh attempt would otherwise hit anyway - immediate and auditable instead of lazy.
/// </summary>
internal sealed class RevokeEmployeeAccessHandler(
    HrDbContext db, UserManager<Employee> userManager, ICurrentUser currentUser, IEmployeeContext employeeContext,
    IDomainEventQueue eventQueue, TimeProvider timeProvider, IPermissionRegistry registry,
    IEffectivePermissionService permissions)
    : ICommandHandler<RevokeEmployeeAccessCommand>
{
    public async Task<Result> HandleAsync(RevokeEmployeeAccessCommand command, CancellationToken ct = default)
    {
        if (string.Equals(currentUser.UserId, command.EmployeeId.ToString(), StringComparison.Ordinal))
        {
            return Result.Failure(EmployeeErrors.CannotRevokeOwnAccess);
        }

        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return scoped;
        }

        Employee? employee = await userManager.FindByIdAsync(command.EmployeeId.ToString());
        if (employee is null)
        {
            return Result.Failure(EmployeeErrors.NotFound);
        }

        Result withinActor = await PrivilegeGuard.EnsureTargetWithinActorAsync(permissions, currentUser, command.EmployeeId, ct);
        if (withinActor.IsFailure)
        {
            return withinActor;
        }

        bool stillHeld = await AccessRails.WouldRemainHeldWithoutEmployeeAsync(
            db, IdentityPermissions.Roles.AssignPermissions, registry, command.EmployeeId, timeProvider, ct);
        if (!stillHeld)
        {
            return Result.Failure(EmployeeErrors.LastAssignPermissionsHolder);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Domain.Identity.Events.EmployeeAccessRevoked? domainEvent = employee.RevokeAccess(now);
        if (domainEvent is not null)
        {
            eventQueue.Enqueue(domainEvent);
            db.Outbox().Enqueue(new IntegrationEvents.EmployeeAccessRevoked(Guid.NewGuid(), now, employee.Id)); // RV6 (HR-L1)
        }

        List<Domain.Identity.RefreshToken> activeTokens = await db.RefreshTokens
            .Where(t => t.EmployeeId == employee.Id && t.RevokedAt == null)
            .ToListAsync(ct);
        foreach (Domain.Identity.RefreshToken activeToken in activeTokens)
        {
            activeToken.Revoke(now);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
