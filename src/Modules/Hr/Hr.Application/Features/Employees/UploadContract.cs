using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Files;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Hr.Infrastructure.Files;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

internal sealed class UploadContractValidator : AbstractValidator<UploadContractCommand>
{
    public UploadContractValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.OriginalFileName).NotEmpty();
    }
}

/// <summary>
/// HR.Employees.UploadContract. FR-EMP-003: previous versions are retained, never overwritten -
/// this always inserts a new row and never touches an earlier one (matches the source's real
/// <c>UploadContractAsync</c>, confirmed by H13's research pass). No pointer column exists for
/// "current" contract the way <see cref="Domain.Identity.Employee.ProfileImageFileId"/> does for
/// the profile image - "current" is computed at read time as the highest live
/// <see cref="EmployeeFile.Version"/> (see <see cref="RemoveContractHandler"/>/
/// <see cref="GetEmployeeFilesHandler"/>), matching the source exactly.
/// </summary>
internal sealed class UploadContractHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, FileStorage fileStorage)
    : ICommandHandler<UploadContractCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(UploadContractCommand command, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return Result.Failure<Guid>(scoped.Error);
        }

        bool exists = await db.Users.AnyAsync(e => e.Id == command.EmployeeId, ct);
        if (!exists)
        {
            return Result.Failure<Guid>(EmployeeErrors.NotFound);
        }

        string extension = Path.GetExtension(command.OriginalFileName).ToLowerInvariant();
        Result validated = await FileValidation.ValidateContractAsync(db, extension, command.Content, ct);
        if (validated.IsFailure)
        {
            return Result.Failure<Guid>(validated.Error);
        }

        (string relativePath, string sha256) = await fileStorage.SaveAsync(command.EmployeeId, extension, command.Content, ct);

        int? maxVersion = await db.EmployeeFiles
            .Where(f => f.EmployeeId == command.EmployeeId && f.Purpose == FilePurpose.Contract)
            .MaxAsync(f => (int?)f.Version, ct);

        var file = EmployeeFile.Create(
            command.EmployeeId, FilePurpose.Contract, command.OriginalFileName, relativePath,
            FileValidation.ContentTypeFor(extension), command.Content.LongLength, sha256,
            (maxVersion ?? 0) + 1, Guid.Parse(currentUser.UserId!));

        db.EmployeeFiles.Add(file);
        await db.SaveChangesAsync(ct);
        return Result.Success(file.Id);
    }
}
