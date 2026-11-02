using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Departments;
using Hr.Domain;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Departments;

internal sealed class UpdateDepartmentValidator : AbstractValidator<UpdateDepartmentCommand>
{
    public UpdateDepartmentValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Code).NotEmpty().MaximumLength(20);
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
    }
}

/// <summary>HR.Departments.Update.</summary>
internal sealed class UpdateDepartmentHandler(HrDbContext db) : ICommandHandler<UpdateDepartmentCommand>
{
    public async Task<Result> HandleAsync(UpdateDepartmentCommand command, CancellationToken ct = default)
    {
        Department? department = await db.Departments.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (department is null)
        {
            return Result.Failure(DepartmentErrors.NotFound);
        }

        if (await db.Departments.AnyAsync(d => d.Code == command.Code && d.Id != command.Id, ct))
        {
            return Result.Failure(DepartmentErrors.CodeTaken(command.Code));
        }

        Result updateResult = department.Update(command.Code, command.NameAr);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
