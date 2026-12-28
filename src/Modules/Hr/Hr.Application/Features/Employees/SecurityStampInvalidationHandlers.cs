using Hr.Domain.Identity;
using Hr.Domain.Identity.Events;
using Microsoft.AspNetCore.Identity;
using SharedKernel;

namespace Hr.Application.Features.Employees;

/// <summary>
/// FR-ROL-005/ACCESS-MANAGEMENT §7: bumps <c>AspNetUsers.SecurityStamp</c> for
/// <see cref="IStampInvalidatingEvent.AffectedUserId"/> when dispatched. <c>IStampInvalidatingEvent</c>
/// itself (H1) and <c>DomainEventDispatcher&lt;TContext&gt;</c> (B2) both already existed, but no
/// handler for either concrete stamp-invalidating event type (<see cref="EmployeeStatusChanged"/>,
/// <see cref="EmployeeAccessRevoked"/>) was ever registered - nothing raised them for real before
/// H12 (<see cref="Employee.ChangeStatus"/>/<see cref="Employee.RevokeAccess"/> existed since H1
/// but no handler called them until this session). Found while building H12's own verification,
/// the same class of gap as H3's transaction-rollback bug and H8's analyzer-wiring gap: a
/// documented, expected mechanism that would have silently never run. Closed here, not shipped.
/// <para>
/// <c>UserManager.UpdateSecurityStampAsync</c> resolves the same scoped <c>HrDbContext</c> the
/// command handler that raised the event is already using (both come from the same DI scope,
/// and <c>DomainEventDispatcher</c> runs inside the same ambient transaction
/// <c>DomainEventDispatchDecorator</c> opened) - the stamp bump commits or rolls back with the
/// rest of the command, never as a separate write.
/// </para>
/// </summary>
internal sealed class EmployeeStatusChangedStampHandler(UserManager<Employee> userManager) : IDomainEventHandler<EmployeeStatusChanged>
{
    public Task Handle(EmployeeStatusChanged domainEvent, CancellationToken cancellationToken) =>
        StampBump.BumpStampAsync(userManager, domainEvent.AffectedUserId);
}

internal sealed class EmployeeAccessRevokedStampHandler(UserManager<Employee> userManager) : IDomainEventHandler<EmployeeAccessRevoked>
{
    public Task Handle(EmployeeAccessRevoked domainEvent, CancellationToken cancellationToken) =>
        StampBump.BumpStampAsync(userManager, domainEvent.AffectedUserId);
}

file static class StampBump
{
    public static async Task BumpStampAsync(UserManager<Employee> userManager, Guid employeeId)
    {
        Employee? employee = await userManager.FindByIdAsync(employeeId.ToString());
        // association_docs#262: a null stamp means sign-in was never granted: no token to end, and a stamp would let a role be given.
        if (employee?.SecurityStamp is not null)
        {
            await userManager.UpdateSecurityStampAsync(employee);
        }
    }
}
