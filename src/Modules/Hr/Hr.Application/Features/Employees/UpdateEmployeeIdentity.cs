using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Hr.Application.Features.Employees;

internal sealed class UpdateEmployeeIdentityValidator : AbstractValidator<UpdateEmployeeIdentityCommand>
{
    public UpdateEmployeeIdentityValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.EmployeeNumber).NotEmpty().MaximumLength(50);
        RuleFor(c => c.NationalId).NotEmpty().MaximumLength(14);
    }
}

/// <summary>
/// FR-EMP-005: the endpoint stacks both HR.Employees.Update and HR.Employees.UpdateIdentity -
/// this handler enforces neither itself. Only 2 retry attempts on a username collision, fewer
/// than Create/Update's 3 - matches the source's own reasoning: this is a deliberate identity
/// edit an admin is watching, not a routine field change, so a second collision is reported
/// rather than silently retried again.
/// <para>
/// D1 (FIX-1) - this DOES retry (the plan's own text describing it as "catches once and returns"
/// did not match the code, found only by testing it directly): <c>regenerateUserName</c> is
/// decided ONCE, before the loop's first attempt, exactly like <see cref="UpdateEmployeeHandler"/> -
/// see <see cref="Employee.UpdateIdentity"/>'s own class doc for the real bug this replaces, which
/// is doubly present here since this method also reassigns <c>EmployeeNumber</c> itself on every
/// call.
/// </para>
/// </summary>
internal sealed class UpdateEmployeeIdentityHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : ICommandHandler<UpdateEmployeeIdentityCommand>
{
    private const int MaxAttempts = 2;

    public async Task<Result> HandleAsync(UpdateEmployeeIdentityCommand command, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.Id, ct);
        if (scoped.IsFailure)
        {
            return scoped;
        }

        Employee? employee = await db.Users.FirstOrDefaultAsync(e => e.Id == command.Id, ct);
        if (employee is null)
        {
            return Result.Failure(EmployeeErrors.NotFound);
        }

        // The 14-digit structural check only runs when the National ID actually changed - lets
        // the seeded admin's legacy placeholder stay correctable on EmployeeNumber alone,
        // matching the source's own reasoning exactly.
        DateOnly today = OrganizationCalendar.Today(timeProvider); // RV6 (HR-L6): the local date, not the UTC one
        if (command.NationalId != employee.NationalId
            && !EgyptianNationalId.TryParse(command.NationalId, today, out _))
        {
            return Result.Failure(EmployeeErrors.NationalIdInvalidFormat);
        }

        bool regenerateUserName = string.IsNullOrEmpty(employee.UserName) || employee.UserName == employee.EmployeeNumber;

        int userNameRetrySuffix = 0;
        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            Result updateIdentityResult = employee.UpdateIdentity(command.EmployeeNumber, command.NationalId, today, regenerateUserName, userNameRetrySuffix);
            if (updateIdentityResult.IsFailure)
            {
                return updateIdentityResult.Error;
            }


            try
            {
                await db.SaveChangesAsync(ct);
                return Result.Success();
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" } pg)
            {
                if (pg.ConstraintName == "UserNameIndex")
                {
                    userNameRetrySuffix++;
                    continue;
                }

                return Result.Failure(pg.ConstraintName == "IX_AspNetUsers_NationalId"
                    ? EmployeeErrors.NationalIdTaken
                    : EmployeeErrors.EmployeeNumberTaken);
            }
        }

        return Result.Failure(EmployeeErrors.UserNameGenerationFailed);
    }
}
