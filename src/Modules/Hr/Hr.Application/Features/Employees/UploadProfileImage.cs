using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Files;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Files;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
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
/// image on replace - see PROGRESS.md's H13 entry). "Current" for a profile image was never decided
/// by <see cref="EmployeeFile.IsActive"/> to begin with - it is, and stays, whichever row
/// <see cref="Employee.ProfileImageFileId"/> points at (see that property's own doc comment) - so
/// leaving the superseded row's <c>IsActive</c> untouched costs a client nothing and keeps its
/// upload history visible in <c>GetEmployeeFilesQuery</c>, which filters on <c>IsActive</c>.
/// </para>
/// <para>
/// D3 (FIX-1): writes to a temp path first (<see cref="IFileStorage.WriteTempAsync"/>) and only
/// moves the file into its permanent location (<see cref="IFileStorage.Commit"/>) once
/// <c>SaveChangesAsync</c> has returned without throwing. <b>FIX-3 correction:</b> that is not the
/// same moment as "the row has committed" - <see cref="BuildingBlocks.Behaviors.
/// DomainEventDispatchDecorator{TContext}"/> owns the ambient transaction and calls
/// <c>CommitAsync</c> only after this handler returns, so <c>Commit</c> still runs on a row that is
/// technically uncommitted. <b>FIX-4 correction:</b> the residual window is <c>CommitAsync</c>
/// alone, not "domain-event dispatch or the commit itself" as FIX-3's own text first put it - this
/// handler raises no domain event (<see cref="Domain.Files.EmployeeFile.Create"/> and
/// <see cref="Employee.SetProfileImage"/> are both plain field assignment), so
/// <c>DispatchAsync</c> is a no-op here and cannot itself fail. What the window narrows to is real
/// (from "any save failure" down to "<c>CommitAsync</c> failing after a successful save"), just
/// not closed to zero; what survives it is one unreferenced file on a storage root this module
/// never deletes from anyway (BR-007, CLAUDE.md's answered-questions #4). Closing it fully would
/// need a post-commit action queue the decorator drains after <c>CommitAsync</c> - nothing else in
/// this codebase needs one yet, so it was not built for this alone.
/// </para>
/// </summary>
internal sealed class UploadProfileImageHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, IFileStorage fileStorage)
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

        PendingFileWrite pending = await fileStorage.WriteTempAsync("HR", "Employee", command.EmployeeId, extension, command.Content, ct);

        int? maxVersion = await db.EmployeeFiles
            .Where(f => f.EmployeeId == command.EmployeeId && f.Purpose == FilePurpose.ProfileImage)
            .MaxAsync(f => (int?)f.Version, ct);

        Result<EmployeeFile> fileResult = EmployeeFile.Create(
            command.EmployeeId, FilePurpose.ProfileImage, command.OriginalFileName, pending.RelativePath,
            FileValidation.ContentTypeFor(extension), command.Content.LongLength, pending.Sha256,
            (maxVersion ?? 0) + 1, Guid.Parse(currentUser.UserId!));
        if (fileResult.IsFailure)
        {
            return fileResult.Error;
        }

        EmployeeFile file = fileResult.Value!;

        db.EmployeeFiles.Add(file);
        employee.SetProfileImage(file.Id);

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
