using BuildingBlocks.Messaging;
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

namespace Hr.Application.Features.Employees;

internal sealed class RevokeEmployeeAccessValidator : AbstractValidator<RevokeEmployeeAccessCommand>
{
    public RevokeEmployeeAccessValidator() => RuleFor(c => c.EmployeeId).NotEmpty();
}

/// <summary>
/// HR.Employees.RevokeAccess. FR-ACT-002. Guarded by G1
/// (<see cref="AccessRails.WouldRemainHeldWithoutEmployeeAsync"/>) - cannot revoke the last enabled
/// holder of <c>Identity.Roles.AssignPermissions</c>, matching the source's own guard exactly. No
/// <c>ScopeGuard</c> call and no G5 self-check yet - both land in SEC-2/Part B, alongside the
/// other 13 employee-targeted commands the same review flagged; this session only closes the
/// authentication-layer half. <see cref="Employee.RevokeAccess"/>'s own <c>EmployeeAccessRevoked</c>
/// event is <c>IStampInvalidatingEvent</c>, and <see cref="EmployeeAccessRevokedStampHandler"/>
/// bumps the security stamp, which SEC-1/A2's per-request revalidation now actually reads - so the
/// access token stops working within one request, not up to 15 minutes later. SEC-1/A3: also
/// revokes every active refresh token explicitly, rather than leaving it to the stamp-snapshot
/// mismatch the next refresh attempt would otherwise hit anyway - immediate and auditable instead
/// of lazy.
/// </summary>
internal sealed class RevokeEmployeeAccessHandler(
    HrDbContext db, UserManager<Employee> userManager, IDomainEventQueue eventQueue, TimeProvider timeProvider)
    : ICommandHandler<RevokeEmployeeAccessCommand>
{
    public async Task<Result> HandleAsync(RevokeEmployeeAccessCommand command, CancellationToken ct = default)
    {
        Employee? employee = await userManager.FindByIdAsync(command.EmployeeId.ToString());
        if (employee is null)
        {
            return Result.Failure(EmployeeErrors.NotFound);
        }

        bool stillHeld = await AccessRails.WouldRemainHeldWithoutEmployeeAsync(
            db, IdentityPermissions.Roles.AssignPermissions, command.EmployeeId, ct);
        if (!stillHeld)
        {
            return Result.Failure(EmployeeErrors.LastAssignPermissionsHolder);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Domain.Identity.Events.EmployeeAccessRevoked? domainEvent = employee.RevokeAccess(now);
        if (domainEvent is not null)
        {
            eventQueue.Enqueue(domainEvent);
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
