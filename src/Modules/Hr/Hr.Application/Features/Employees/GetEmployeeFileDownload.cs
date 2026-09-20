using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Domain.Files;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

internal sealed class GetEmployeeFileDownloadValidator : AbstractValidator<GetEmployeeFileDownloadQuery>
{
    public GetEmployeeFileDownloadValidator()
    {
        RuleFor(q => q.EmployeeId).NotEmpty();
        RuleFor(q => q.FileId).NotEmpty();
    }
}

/// <summary>
/// HR.Employees.View (D2/FIX-1). Scoped via <c>ScopeGuard</c> exactly like
/// <see cref="GetEmployeeFilesHandler"/> - the same previously-shipped-IDOR class H13 already
/// closed for the list read applies identically to a direct-by-id download; without this, a
/// scope-limited manager could download a foreign employee's file by guessing/enumerating its
/// <c>fileId</c> even though the list endpoint never surfaced it to them.
/// <para>
/// Filters on <see cref="EmployeeFile.IsActive"/> too: a soft-removed file (BR-007 - the bytes stay
/// on disk, only the row is marked inactive) must not be downloadable through the API even though
/// nothing ever deletes it from disk - "removed" means gone from the API surface, not gone from
/// storage.
/// </para>
/// </summary>
internal sealed class GetEmployeeFileDownloadHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : IQueryHandler<GetEmployeeFileDownloadQuery, EmployeeFileDownload>
{
    public async Task<Result<EmployeeFileDownload>> HandleAsync(GetEmployeeFileDownloadQuery query, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, query.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return Result.Failure<EmployeeFileDownload>(scoped.Error);
        }

        EmployeeFile? file = await db.EmployeeFiles.FirstOrDefaultAsync(
            f => f.Id == query.FileId && f.EmployeeId == query.EmployeeId && f.IsActive, ct);
        if (file is null)
        {
            return Result.Failure<EmployeeFileDownload>(EmployeeErrors.FileNotFound);
        }

        return Result.Success(new EmployeeFileDownload(file.RelativePath, file.ContentType, file.OriginalName));
    }
}
