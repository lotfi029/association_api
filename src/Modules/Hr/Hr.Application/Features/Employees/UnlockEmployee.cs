using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Microsoft.AspNetCore.Identity;
using SharedKernel;

namespace Hr.Application.Features.Employees;

internal sealed class UnlockEmployeeValidator : AbstractValidator<UnlockEmployeeCommand>
{
    public UnlockEmployeeValidator() => RuleFor(c => c.EmployeeId).NotEmpty();
}

/// <summary>
/// HR.Employees.Unlock. FR-ACT-007: clears <c>LockoutEnd</c> directly - a plain property
/// assignment on the <c>IdentityUser&lt;Guid&gt;</c>-derived entity, matching the source's own
/// literal mechanism exactly (not a <c>UserManager.SetLockoutEndDateAsync</c> call, not a custom
/// failed-attempt counter - <c>AccessFailedCount</c> is untouched, confirmed absent from the
/// source). No <c>ScopeGuard</c> call, no G5 self-check.
/// </summary>
internal sealed class UnlockEmployeeHandler(HrDbContext db, UserManager<Employee> userManager) : ICommandHandler<UnlockEmployeeCommand>
{
    public async Task<Result> HandleAsync(UnlockEmployeeCommand command, CancellationToken ct = default)
    {
        Employee? employee = await userManager.FindByIdAsync(command.EmployeeId.ToString());
        if (employee is null)
        {
            return Result.Failure(EmployeeErrors.NotFound);
        }

        employee.LockoutEnd = null;
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
