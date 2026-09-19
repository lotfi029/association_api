using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Departments;
using Hr.Domain;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Departments;

internal sealed class CreateDepartmentValidator : AbstractValidator<CreateDepartmentCommand>
{
    public CreateDepartmentValidator()
    {
        RuleFor(c => c.Code).NotEmpty().MaximumLength(20);
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NameEn).MaximumLength(150);
    }
}

/// <summary>HR.Departments.Create.</summary>
internal sealed class CreateDepartmentHandler(HrDbContext db) : ICommandHandler<CreateDepartmentCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateDepartmentCommand command, CancellationToken ct = default)
    {
        if (await db.Departments.AnyAsync(d => d.Code == command.Code, ct))
        {
            return Result.Failure<Guid>(DepartmentErrors.CodeTaken(command.Code));
        }

        var department = Department.Create(command.Code, command.NameAr, command.NameEn);
        db.Departments.Add(department);
        await db.SaveChangesAsync(ct);
        return Result.Success(department.Id);
    }
}
