using BuildingBlocks;
using BuildingBlocks.Messaging;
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

namespace Hr.Application.Features.Employees;

internal sealed class ChangeEmployeeStatusValidator : AbstractValidator<ChangeEmployeeStatusCommand>
{
    public ChangeEmployeeStatusValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NewStatus).Must(s => Enum.TryParse<EmploymentStatus>(s, out _))
            .WithMessage("NewStatus must be a valid employment status.");
    }
}

/// <summary>
/// HR.Employees.ChangeStatus. Scoped via <c>ScopeGuard</c> against <c>HR.Employees.View</c> -
/// matches the source's own real `ChangeStatusAsync` exactly. A transition away from Active
/// checked against G1 (<c>AccessRails.WouldRemainHeldWithoutEmployeeAsync</c>) BEFORE the mutation
/// - stripping system access from the last enabled holder of <c>Identity.Roles.AssignPermissions</c>
/// would lock the organization out of ever granting it again, the same rail H4/H5's role/
/// permission removal paths already enforce.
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
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, IDomainEventQueue eventQueue, TimeProvider timeProvider)
    : ICommandHandler<ChangeEmployeeStatusCommand>
{
    public async Task<Result> HandleAsync(ChangeEmployeeStatusCommand command, CancellationToken ct = default)
    {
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

        EmploymentStatus newStatus = Enum.Parse<EmploymentStatus>(command.NewStatus);

        if (newStatus != EmploymentStatus.Active)
        {
            bool stillHeld = await AccessRails.WouldRemainHeldWithoutEmployeeAsync(
                db, IdentityPermissions.Roles.AssignPermissions, command.Id, ct);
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

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
