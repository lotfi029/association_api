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

internal sealed class UpdateEmployeeValidator : AbstractValidator<UpdateEmployeeCommand>
{
    public UpdateEmployeeValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.FirstNameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.LastNameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.FirstNameEn).MaximumLength(150);
        RuleFor(c => c.LastNameEn).MaximumLength(150);
        RuleFor(c => c.JobTitleId).GreaterThan(0);
        RuleFor(c => c.DepartmentId).NotEmpty();
        RuleFor(c => c.ContractTypeId).GreaterThan(0);
        RuleFor(c => c.HireDate).NotEqual(default(DateOnly));
        RuleFor(c => c.Notes).MaximumLength(1000);
        RuleFor(c => c.Email).EmailAddress().MaximumLength(256).When(c => !string.IsNullOrWhiteSpace(c.Email));
        RuleFor(c => c.PhoneNumber).MaximumLength(50);
        RuleFor(c => c.Address).MaximumLength(500);
    }
}

/// <summary>
/// HR.Employees.Update. FR-EMP-005's general-fields half - never touches EmployeeNumber/
/// NationalId. Scope-checked via <see cref="ScopeGuard"/> against <c>HR.Employees.View</c>, not
/// <c>.Update</c> - matches the source exactly (the scope question is "can this caller see this
/// employee at all", decoupled from the write permission gating the endpoint itself; H8's own
/// doc comment on <c>ScopeGuard</c> already records this asymmetry).
/// </summary>
internal sealed class UpdateEmployeeHandler(HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext)
    : ICommandHandler<UpdateEmployeeCommand>
{
    private const int MaxAttempts = 3;

    public async Task<Result> HandleAsync(UpdateEmployeeCommand command, CancellationToken ct = default)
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

        int userNameRetrySuffix = 0;
        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            employee.Update(
                command.FirstNameAr, command.LastNameAr, command.FirstNameEn, command.LastNameEn,
                command.JobTitleId, command.DepartmentId, command.ContractTypeId, command.HireDate,
                command.Notes, command.Email, command.PhoneNumber, command.DateOfBirth, command.Address, userNameRetrySuffix);

            try
            {
                await db.SaveChangesAsync(ct);
                return Result.Success();
            }
            catch (DbUpdateException ex) when (IsUserNameViolation(ex))
            {
                userNameRetrySuffix++;
            }
        }

        return Result.Failure(EmployeeErrors.UserNameGenerationFailed);
    }

    private static bool IsUserNameViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: "23505", ConstraintName: "UserNameIndex" };
}
