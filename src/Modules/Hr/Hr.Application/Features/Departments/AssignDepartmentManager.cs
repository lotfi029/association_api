using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Departments;
using Hr.Domain;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Departments;

internal sealed class AssignDepartmentManagerValidator : AbstractValidator<AssignDepartmentManagerCommand>
{
    public AssignDepartmentManagerValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>
/// HR.Departments.AssignManager. FR-SCP-001: bumps both the previous and the new manager's
/// security stamp in the same call - <see cref="Hr.Contracts.IEmployeeContext.ManagedDepartmentIds"/>
/// for either would otherwise be stale until their token naturally expires. Matches the source's
/// own reasoning exactly. A null stamp stays null (association_docs#262): sign-in was never granted, so there is no token to end, and a stamp
/// would let a role be given.
/// </summary>
internal sealed class AssignDepartmentManagerHandler(HrDbContext db, UserManager<Employee> userManager)
    : ICommandHandler<AssignDepartmentManagerCommand>
{
    public async Task<Result> HandleAsync(AssignDepartmentManagerCommand command, CancellationToken ct = default)
    {
        Department? department = await db.Departments.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (department is null)
        {
            return Result.Failure(DepartmentErrors.NotFound);
        }

        // RV6 (HR-L3): ManagerId has no FK - a wrong id or a terminated employee used to be stored (and the stamp bump
        // skipped silently). The new manager must exist and be Active.
        if (command.ManagerId is { } candidateId)
        {
            Employee? candidate = await userManager.FindByIdAsync(candidateId.ToString());
            if (candidate is null)
            {
                return Result.Failure(EmployeeErrors.NotFound);
            }

            if (candidate.EmploymentStatus != EmploymentStatus.Active)
            {
                return Result.Failure(DepartmentErrors.ManagerNotActive);
            }
        }

        Guid? previousManagerId = department.ManagerId;
        department.AssignManager(command.ManagerId);
        await db.SaveChangesAsync(ct);

        if (previousManagerId is { } previous)
        {
            Employee? previousManager = await userManager.FindByIdAsync(previous.ToString());
            if (previousManager?.SecurityStamp is not null)
            {
                await userManager.UpdateSecurityStampAsync(previousManager);
            }
        }

        if (command.ManagerId is { } newManagerId)
        {
            Employee? newManager = await userManager.FindByIdAsync(newManagerId.ToString());
            if (newManager?.SecurityStamp is not null)
            {
                await userManager.UpdateSecurityStampAsync(newManager);
            }
        }

        return Result.Success();
    }
}
