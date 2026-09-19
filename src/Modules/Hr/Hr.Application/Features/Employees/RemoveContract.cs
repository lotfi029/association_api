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
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

internal sealed class RemoveContractValidator : AbstractValidator<RemoveContractCommand>
{
    public RemoveContractValidator() => RuleFor(c => c.EmployeeId).NotEmpty();
}

/// <summary>
/// HR.Employees.RemoveContract. Removes only the CURRENT contract - the highest-versioned live
/// row for this employee - matching the source's own <c>RemoveContractAsync</c> exactly: earlier,
/// already-superseded versions are untouched, since they were never "current" to begin with.
/// </summary>
internal sealed class RemoveContractHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : ICommandHandler<RemoveContractCommand>
{
    public async Task<Result> HandleAsync(RemoveContractCommand command, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return scoped;
        }

        EmployeeFile? current = await db.EmployeeFiles
            .Where(f => f.EmployeeId == command.EmployeeId && f.Purpose == FilePurpose.Contract && f.IsActive)
            .OrderByDescending(f => f.Version)
            .FirstOrDefaultAsync(ct);

        if (current is null)
        {
            return Result.Failure(EmployeeErrors.FileNotFound);
        }

        current.MarkRemoved();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
