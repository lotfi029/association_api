using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Files;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Files;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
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
/// <para>
/// D3 (FIX-1): writes to a temp path first (<see cref="IFileStorage.WriteTempAsync"/>) and only
/// moves the file into its permanent location (<see cref="IFileStorage.Commit"/>) once
/// <c>SaveChangesAsync</c> has returned without throwing - a failed save deletes the temp file
/// instead of leaving it orphaned on disk forever. <b>FIX-3 correction:</b> that moment is not the
/// same as "the row has committed" - see <see cref="UploadProfileImageHandler"/>'s own doc comment
/// for why, and for the size and acceptance of the residual window.
/// </para>
/// </summary>
internal sealed class UploadContractHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, IFileStorage fileStorage)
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

        PendingFileWrite pending = await fileStorage.WriteTempAsync("HR", "Employee", command.EmployeeId, extension, command.Content, ct);

        int? maxVersion = await db.EmployeeFiles
            .Where(f => f.EmployeeId == command.EmployeeId && f.Purpose == FilePurpose.Contract)
            .MaxAsync(f => (int?)f.Version, ct);

        Result<EmployeeFile> fileResult = EmployeeFile.Create(
            command.EmployeeId, FilePurpose.Contract, command.OriginalFileName, pending.RelativePath,
            FileValidation.ContentTypeFor(extension), command.Content.LongLength, pending.Sha256,
            (maxVersion ?? 0) + 1, Guid.Parse(currentUser.UserId!));
        if (fileResult.IsFailure)
        {
            return fileResult.Error;
        }

        EmployeeFile file = fileResult.Value!;

        db.EmployeeFiles.Add(file);

        bool committed = false;
        try
        {
            await db.SaveChangesAsync(ct);
            committed = true;
        }
        finally
        {
            if (committed)
            {
                fileStorage.Commit(pending);
            }
            else
            {
                await fileStorage.DeleteAsync(pending, ct);
            }
        }

        return Result.Success(file.Id);
    }
}
