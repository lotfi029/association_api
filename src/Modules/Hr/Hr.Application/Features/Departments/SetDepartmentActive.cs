using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Departments;
using Hr.Domain;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Departments;

internal sealed class SetDepartmentActiveValidator : AbstractValidator<SetDepartmentActiveCommand>
{
    public SetDepartmentActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>HR.Departments.Update. BR-007: a status flag, never a row delete.</summary>
internal sealed class SetDepartmentActiveHandler(HrDbContext db) : ICommandHandler<SetDepartmentActiveCommand>
{
    public async Task<Result> HandleAsync(SetDepartmentActiveCommand command, CancellationToken ct = default)
    {
        Department? department = await db.Departments.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (department is null)
        {
            return Result.Failure(DepartmentErrors.NotFound);
        }

        if (command.IsActive)
        {
            department.Activate();
        }
        else
        {
            department.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
