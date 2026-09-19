using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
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
/// <c>ScopeGuard</c> call and no G5 self-check, both confirmed absent from the source. Does NOT
/// explicitly revoke this employee's refresh tokens - <see cref="Employee.RevokeAccess"/>'s own
/// <c>EmployeeAccessRevoked</c> event is <c>IStampInvalidatingEvent</c>, and
/// <see cref="EmployeeAccessRevokedStampHandler"/> (this same session) bumps the security stamp;
/// FR-ACT-004's access check already re-reads <c>HasSystemAccess</c> on every refresh regardless.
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

        Domain.Identity.Events.EmployeeAccessRevoked? domainEvent = employee.RevokeAccess(timeProvider.GetUtcNow());
        if (domainEvent is not null)
        {
            eventQueue.Enqueue(domainEvent);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
