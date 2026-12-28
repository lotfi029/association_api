using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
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
/// then <see cref="Employee.MarkPasswordReset"/> forces the next sign-in to change it and stamps
/// <see cref="Employee.PasswordChangedAt"/> - without the latter (SEC-1/A4), the password-age
/// check still saw the OLD timestamp against the brand-new password and could return
/// <c>Auth.PasswordExpired</c> immediately, with <c>/change-password</c> itself requiring
/// authentication and so no way back short of a second admin reset. Also writes a
/// <see cref="PasswordHistoryEntry"/> (A4) - previously an admin reset escaped the reuse check
/// <c>ChangePasswordHandler</c> enforces, since nothing recorded the reset hash - and
/// revokes every active refresh token for this employee (A3), the same as
/// <c>ChangePasswordHandler</c>. No email is sent and nothing is returned - the
/// admin-typed plaintext exists only in this request; force-change-on-next-login is the only
/// communication path. The generated-password variant is
/// <see cref="ResetEmployeePasswordWithGeneratedPasswordHandler"/>. SEC-2/B1: now scope-checked via <c>ScopeGuard</c> - the source has no
/// such check, but the source is a WPF desktop app with no HTTP surface to leak the whole
/// workforce through. No G5 self-check - resetting a password one already authenticates with is
/// not an escalation.
/// </summary>
internal sealed class ResetEmployeePasswordHandler(
    HrDbContext db, UserManager<Employee> userManager, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider,
    IEffectivePermissionService permissions)
    : ICommandHandler<ResetEmployeePasswordCommand>
{
    public async Task<Result> HandleAsync(ResetEmployeePasswordCommand command, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return scoped;
        }

        Employee? employee = await userManager.FindByIdAsync(command.EmployeeId.ToString());
        if (employee is null)
        {
            return Result.Failure(EmployeeErrors.NotFound);
        }

        // RV1 (HR-H2, N8): G6 - no reset of a more-privileged account (e.g. HR resetting Admin).
        Result withinActor = await PrivilegeGuard.EnsureTargetWithinActorAsync(permissions, currentUser, employee.Id, ct);
        if (withinActor.IsFailure)
        {
            return withinActor;
        }

        // association_docs#262: only for a person who was granted sign-in once, even if it is turned off now. Setting a first password here would
        // also set the stamp, and a stamp lets a role be given.
        if (employee.SecurityStamp is null)
        {
            return Result.Failure(EmployeeErrors.AccessNotGranted);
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

        DateTimeOffset now = timeProvider.GetUtcNow();
        employee.MarkPasswordReset(now);
        Result<PasswordHistoryEntry> passwordHistoryEntry1 = PasswordHistoryEntry.Record(employee.Id, employee.PasswordHash!, now).AddTo(db.PasswordHistory);
        if (passwordHistoryEntry1.IsFailure)
        {
            return passwordHistoryEntry1.Error;
        }


        List<RefreshToken> activeTokens = await db.RefreshTokens
            .Where(t => t.EmployeeId == employee.Id && t.RevokedAt == null)
            .ToListAsync(ct);
        foreach (RefreshToken activeToken in activeTokens)
        {
            activeToken.Revoke(now);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ResetEmployeePasswordWithGeneratedPasswordValidator : AbstractValidator<ResetEmployeePasswordWithGeneratedPasswordCommand>
{
    public ResetEmployeePasswordWithGeneratedPasswordValidator() => RuleFor(c => c.EmployeeId).NotEmpty();
}

/// <summary>association_docs#178: HR.Employees.ResetPassword. Sends a password from <see cref="PasswordComplexity.GenerateAsync"/>
/// through <see cref="ResetEmployeePasswordHandler"/>, so every rule of the typed reset holds here too. That handler is built
/// here, not injected: the registered one opens its own transaction, and this command already runs in one. The plaintext is
/// returned on success only.</summary>
internal sealed class ResetEmployeePasswordWithGeneratedPasswordHandler(
    HrDbContext db, UserManager<Employee> userManager, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider,
    IEffectivePermissionService permissions)
    : ICommandHandler<ResetEmployeePasswordWithGeneratedPasswordCommand, string>
{
    public async Task<Result<string>> HandleAsync(ResetEmployeePasswordWithGeneratedPasswordCommand command, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return Result.Failure<string>(scoped.Error);
        }

        string password = await PasswordComplexity.GenerateAsync(db, ct);

        var typedReset = new ResetEmployeePasswordHandler(db, userManager, currentUser, employeeContext, timeProvider, permissions);
        Result reset = await typedReset.HandleAsync(new ResetEmployeePasswordCommand(command.EmployeeId, password), ct);
        return reset.IsSuccess ? Result.Success(password) : Result.Failure<string>(reset.Error);
    }
}
