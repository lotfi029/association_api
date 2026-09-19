using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Domain.Files;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

internal sealed class RemoveProfileImageValidator : AbstractValidator<RemoveProfileImageCommand>
{
    public RemoveProfileImageValidator() => RuleFor(c => c.EmployeeId).NotEmpty();
}

/// <summary>
/// HR.Employees.RemoveProfileImage. BR-007: soft-deletes the <see cref="EmployeeFile"/> row
/// (never touches the file on disk - <see cref="EmployeeFile.MarkRemoved"/>) and clears
/// <see cref="Employee.ProfileImageFileId"/>. Matches the source's own
/// <c>RemoveProfileImageAsync</c> exactly - it does not touch any earlier, already-superseded
/// profile-image rows, only the one currently pointed at.
/// </summary>
internal sealed class RemoveProfileImageHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : ICommandHandler<RemoveProfileImageCommand>
{
    public async Task<Result> HandleAsync(RemoveProfileImageCommand command, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return scoped;
        }

        Employee? employee = await db.Users.FirstOrDefaultAsync(e => e.Id == command.EmployeeId, ct);
        if (employee is null)
        {
            return Result.Failure(EmployeeErrors.NotFound);
        }

        if (employee.ProfileImageFileId is not { } fileId)
        {
            return Result.Failure(EmployeeErrors.FileNotFound);
        }

        EmployeeFile? file = await db.EmployeeFiles.FirstOrDefaultAsync(f => f.Id == fileId, ct);
        file?.MarkRemoved();

        employee.SetProfileImage(null);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
