using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Microsoft.AspNetCore.Identity;
using SharedKernel;

namespace Hr.Application.Features.Employees;

internal sealed class ResetEmployeePasswordValidator : AbstractValidator<ResetEmployeePasswordCommand>
{
    public ResetEmployeePasswordValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.NewPassword).NotEmpty();
    }
}

/// <summary>
/// HR.Employees.ResetPassword. FR-ACT-006: remove-then-add (not a token-based reset flow),
/// then <see cref="Employee.MarkPasswordReset"/> forces the next sign-in to change it. No email
/// is sent and nothing is returned - the admin-typed plaintext exists only in this request; force-
/// change-on-next-login is the only communication path, matching the source exactly (no generated-
/// password variant exists for reset, only for Grant). No <c>ScopeGuard</c> call, no G5 self-check
/// - both confirmed absent from the source.
/// </summary>
internal sealed class ResetEmployeePasswordHandler(HrDbContext db, UserManager<Employee> userManager)
    : ICommandHandler<ResetEmployeePasswordCommand>
{
    public async Task<Result> HandleAsync(ResetEmployeePasswordCommand command, CancellationToken ct = default)
    {
        Employee? employee = await userManager.FindByIdAsync(command.EmployeeId.ToString());
        if (employee is null)
        {
            return Result.Failure(EmployeeErrors.NotFound);
        }

        Error? complexityError = await PasswordComplexity.ValidateAsync(db, command.NewPassword, ct);
        if (complexityError is not null)
        {
            return Result.Failure(complexityError);
        }

        if (await userManager.HasPasswordAsync(employee))
        {
            await userManager.RemovePasswordAsync(employee);
        }

        IdentityResult addResult = await userManager.AddPasswordAsync(employee, command.NewPassword);
        if (!addResult.Succeeded)
        {
            return Result.Failure(EmployeeErrors.PasswordSetFailed(string.Join("; ", addResult.Errors.Select(e => e.Description))));
        }

        employee.MarkPasswordReset();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
