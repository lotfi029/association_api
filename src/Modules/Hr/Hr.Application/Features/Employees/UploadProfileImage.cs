using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Files;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Hr.Infrastructure.Files;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

internal sealed class UploadProfileImageValidator : AbstractValidator<UploadProfileImageCommand>
{
    public UploadProfileImageValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.OriginalFileName).NotEmpty();
    }
}

/// <summary>
/// HR.Employees.UploadProfileImage. Scoped via <c>ScopeGuard</c> against <c>HR.Employees.View</c> -
/// matches the source's own real check, itself a fix for a previously-shipped IDOR (H13's research
/// pass: the source's own file-listing query originally had no scope check at all). Content is
/// already fully read and size-capped by the endpoint's own <c>BoundedStreamReader</c> before this
/// command is built; <see cref="FileValidation"/> here does the purpose-specific extension/Setting-
/// driven size/signature checks.
/// <para>
/// Always inserts a new <see cref="EmployeeFile"/> row (never updates one - matches the source
/// exactly) and repoints <see cref="Employee.SetProfileImage"/> at it. A previous row, if any, is
/// left alone (BR-007; matches the source's own choice not to soft-delete a superseded profile
/// image on replace - see PROGRESS.md's H13 entry).
/// </para>
/// </summary>
internal sealed class UploadProfileImageHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, FileStorage fileStorage)
    : ICommandHandler<UploadProfileImageCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(UploadProfileImageCommand command, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return Result.Failure<Guid>(scoped.Error);
        }

        Employee? employee = await db.Users.FirstOrDefaultAsync(e => e.Id == command.EmployeeId, ct);
        if (employee is null)
        {
            return Result.Failure<Guid>(EmployeeErrors.NotFound);
        }

        string extension = Path.GetExtension(command.OriginalFileName).ToLowerInvariant();
        Result validated = await FileValidation.ValidateProfileImageAsync(db, extension, command.Content, ct);
        if (validated.IsFailure)
        {
            return Result.Failure<Guid>(validated.Error);
        }

        (string relativePath, string sha256) = await fileStorage.SaveAsync(command.EmployeeId, extension, command.Content, ct);

        int? maxVersion = await db.EmployeeFiles
            .Where(f => f.EmployeeId == command.EmployeeId && f.Purpose == FilePurpose.ProfileImage)
            .MaxAsync(f => (int?)f.Version, ct);

        var file = EmployeeFile.Create(
            command.EmployeeId, FilePurpose.ProfileImage, command.OriginalFileName, relativePath,
            FileValidation.ContentTypeFor(extension), command.Content.LongLength, sha256,
            (maxVersion ?? 0) + 1, Guid.Parse(currentUser.UserId!));

        db.EmployeeFiles.Add(file);
        employee.SetProfileImage(file.Id);
        await db.SaveChangesAsync(ct);
        return Result.Success(file.Id);
    }
}
