using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

internal sealed class GetEmployeeFilesValidator : AbstractValidator<GetEmployeeFilesQuery>
{
    public GetEmployeeFilesValidator() => RuleFor(q => q.EmployeeId).NotEmpty();
}

/// <summary>
/// HR.Employees.View. H13, not in the plan's own placeholder count - added for the same reason H4
/// kept <c>GetEmployeeRolesAsync</c> beyond its placeholder count: without a query, an upload has
/// no contract-respecting way to be verified or displayed. Scoped via <c>ScopeGuard</c> - matches
/// the source's own fix for a previously-shipped IDOR (H13's research pass: <c>ListFilesAsync</c>
/// originally took an employee id with no scope check at all, letting a department-scoped manager
/// enumerate any employee's file metadata by passing a foreign id).
/// </summary>
internal sealed class GetEmployeeFilesHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : IQueryHandler<GetEmployeeFilesQuery, IReadOnlyList<EmployeeFileItem>>
{
    public async Task<Result<IReadOnlyList<EmployeeFileItem>>> HandleAsync(GetEmployeeFilesQuery query, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, query.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return Result.Failure<IReadOnlyList<EmployeeFileItem>>(scoped.Error);
        }

        List<EmployeeFileItem> items = await db.EmployeeFiles
            .Where(f => f.EmployeeId == query.EmployeeId && f.IsActive)
            .OrderByDescending(f => f.CreatedAtUtc)
            .Select(f => new EmployeeFileItem(
                f.Id, f.Purpose.ToString(), f.OriginalName, f.ContentType, f.SizeBytes, f.Version, f.CreatedAtUtc, f.UploadedBy))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<EmployeeFileItem>>(items);
    }
}
