using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;
using IntegrationEvents = Hr.Contracts.Events;

namespace Hr.Application.Features.Employees;

internal sealed class CreateEmployeeValidator : AbstractValidator<CreateEmployeeCommand>
{
    public CreateEmployeeValidator()
    {
        RuleFor(c => c.FirstNameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.LastNameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NationalId).NotEmpty().MaximumLength(14);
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
/// HR.Employees.Create. FR-ACT-001: never sets a password or grants login capability -
/// <see cref="Employee.Create"/> hard-sets <c>HasSystemAccess = false</c>,
/// <c>MustChangePassword = true</c>; that is entirely <c>GrantAccessCommand</c>'s job (H12).
/// EmployeeNumber is always server-generated (<c>EMP_####</c>, highest existing numeric suffix +
/// 1) - the source's own UI stopped offering a manual field, and this port never had one to begin
/// with. Retries on a unique-constraint collision (employee number regenerated, or a numeric
/// username suffix bumped) up to 3 times total, matching the source's own retry cap for Create.
/// </summary>
// CreateEmployeeHandler: no existing employee to scope against - there is nothing yet for
// ApplyScope to narrow. Association's own Create is org-wide for anyone holding
// HR.Employees.Create, not department-limited; the scope question only starts to apply once a
// row exists (Update/UpdateIdentity/Get, all of which do call ApplyScope/EnsureInScopeAsync).
#pragma warning disable AMS0002
internal sealed class CreateEmployeeHandler(HrDbContext db, TimeProvider timeProvider) : ICommandHandler<CreateEmployeeCommand, Guid>
{
    private const int MaxAttempts = 3;
    private const string EmployeeNumberPrefix = "EMP_";

    /// <summary>RV6 (HR-M5): the partial unique index on NormalizedEmail (migration RV6UniqueNormalizedEmail).</summary>
    internal const string EmailIndexName = "IX_AspNetUsers_NormalizedEmail_Unique";

    public async Task<Result<Guid>> HandleAsync(CreateEmployeeCommand command, CancellationToken ct = default)
    {
        // RV6 (HR-L6): the organisation's local date - a UTC date rejected a Cairo-born-today ID for 2-3 hours a night.
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        if (!EgyptianNationalId.TryParse(command.NationalId, today, out NationalIdInfo nationalId))
        {
            return Result.Failure<Guid>(EmployeeErrors.NationalIdInvalidFormat);
        }

        // RV6 (HR-M5/M6): the lookups exist and are active, the email is unused.
        Result references = await EmployeeReferenceRules.CheckAsync(
            db, db.Users, null, command.DepartmentId, command.JobTitleId, command.ContractTypeId, command.Email, null, ct);
        if (references.IsFailure)
        {
            return Result.Failure<Guid>(references.Error);
        }

        // RV6 (HR-L10): the date of birth is derived from the national ID when the caller leaves it empty (as
        // UpdateIdentity already did); a typed date still wins.
        DateOnly? dateOfBirth = command.DateOfBirth ?? nationalId.DateOfBirth;

        int userNameRetrySuffix = 0;
        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            string employeeNumber = await GenerateEmployeeNumberAsync(ct);

            Result<Employee> employeeResult = Employee.Create(
                employeeNumber, command.FirstNameAr, command.LastNameAr,
                command.NationalId, command.JobTitleId, command.DepartmentId, command.ContractTypeId, command.HireDate,
                command.Notes, command.Email, command.PhoneNumber, dateOfBirth, command.Address, userNameRetrySuffix);
            if (employeeResult.IsFailure)
            {
                return employeeResult.Error;
            }

            Employee employee = employeeResult.Value!;

            db.Users.Add(employee);

            try
            {
                await db.SaveChangesAsync(ct);

                // RV6 (HR-L1): staged only after the insert succeeded (a retried attempt must not carry a stale event), and
                // saved in the same transaction.
                db.Outbox().Enqueue(new IntegrationEvents.EmployeeHired(Guid.NewGuid(), timeProvider.GetUtcNow(), employee.Id, employee.DepartmentId));
                await db.SaveChangesAsync(ct);
                return Result.Success(employee.Id);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex, out string? constraint))
            {
                db.Entry(employee).State = EntityState.Detached;

                if (constraint == "UserNameIndex")
                {
                    userNameRetrySuffix++;
                    continue;
                }

                if (constraint == "IX_AspNetUsers_NationalId")
                {
                    return Result.Failure<Guid>(EmployeeErrors.NationalIdTaken);
                }

                if (constraint == EmailIndexName)
                {
                    return Result.Failure<Guid>(EmployeeErrors.EmailTaken); // RV6 (HR-M5): a concurrent create took it
                }

                // IX_AspNetUsers_EmployeeNumber (or unrecognized) - retry with a freshly
                // regenerated number, same as a username collision.
            }
        }

        return Result.Failure<Guid>(EmployeeErrors.UserNameGenerationFailed);
    }

    private async Task<string> GenerateEmployeeNumberAsync(CancellationToken ct)
    {
        List<string> numbers = await db.Users
                    .Where(u => u.EmployeeNumber.StartsWith(EmployeeNumberPrefix))
                    .Select(u => u.EmployeeNumber)
                    .ToListAsync(ct);

        int max = numbers
            .Select(n => int.TryParse(n.AsSpan(EmployeeNumberPrefix.Length), out int value) ? value : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{EmployeeNumberPrefix}{max + 1:0000}";
    }

    private static bool IsUniqueViolation(DbUpdateException ex, out string? constraint)
    {
        if (ex.InnerException is PostgresException { SqlState: "23505" } pg)
        {
            constraint = pg.ConstraintName;
            return true;
        }

        constraint = null;
        return false;
    }
}
#pragma warning restore AMS0002
