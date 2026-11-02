using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using SharedKernel;
using IntegrationEvents = Hr.Contracts.Events;

namespace Hr.Application.Features.Employees;

internal sealed class GrantEmployeeAccessValidator : AbstractValidator<GrantEmployeeAccessCommand>
{
    public GrantEmployeeAccessValidator()
    {
        RuleFor(c => c.EmployeeId).NotEmpty();
        RuleFor(c => c.InitialPassword).NotEmpty();
    }
}

/// <summary>
/// HR.Employees.GrantAccess. FR-ACT-001: sets the initial password, then
/// <see cref="Employee.GrantAccess"/> (<c>HasSystemAccess = true</c>, <c>MustChangePassword =
/// true</c>, and - SEC-1/A4 - <c>PasswordChangedAt</c> stamped at the same instant) - never
/// assigns a role, that is entirely H4's <c>AssignRoleCommand</c>'s job (matches the source's own
/// module-header comment: "IRoleService.AssignRoleAsync... reused as-is, not redeclared here").
/// Also writes a <see cref="PasswordHistoryEntry"/> for the initial password (A4), so the very
/// first change already has something to check reuse against. SEC-2/B1: now scope-checked via
/// <c>ScopeGuard</c> - the source has none (grepped the whole real `EmployeeAccessService.cs`
/// before this session's SEC-1 entry; unlike Update/UpdateIdentity/ChangeStatus, Grant/Revoke/
/// ResetPassword/Unlock were not scope-checked there), but the source is a WPF desktop app with no
/// HTTP surface to leak the whole workforce through - the same reasoning as every other command
/// this session scopes. No G5 self-check - granting access to oneself is unreachable in practice
/// (a caller with no system access cannot be authenticated to call this in the first place) and
/// not an escalation regardless.
/// </summary>
internal sealed class GrantEmployeeAccessHandler(
    HrDbContext db, UserManager<Employee> userManager, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider,
    IEffectivePermissionService permissions)
    : ICommandHandler<GrantEmployeeAccessCommand>
{
    public async Task<Result> HandleAsync(GrantEmployeeAccessCommand command, CancellationToken ct = default)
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

        // RV1 (HR-H2): a grant over an existing login used to replace its password silently, with no
        // MustChangePassword - a reset that skipped the reset permission. A new password goes through
        // reset. Then G6 (N8): no granting a login to a more-privileged account.
        if (employee.HasSystemAccess)
        {
            return Result.Failure(EmployeeErrors.AlreadyHasAccess);
        }

        Result withinActor = await PrivilegeGuard.EnsureTargetWithinActorAsync(permissions, currentUser, employee.Id, ct);
        if (withinActor.IsFailure)
        {
            return withinActor;
        }

        Result setPassword = await SetInitialPasswordAsync(db, userManager, employee, command.InitialPassword, ct);
        if (setPassword.IsFailure)
        {
            return setPassword;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        employee.GrantAccess(now);
        db.Outbox().Enqueue(new IntegrationEvents.EmployeeAccessGranted(Guid.NewGuid(), now, employee.Id)); // RV6 (HR-L1)
        Result<PasswordHistoryEntry> passwordHistoryEntry1 = PasswordHistoryEntry.Record(employee.Id, employee.PasswordHash!, now).AddTo(db.PasswordHistory);
        if (passwordHistoryEntry1.IsFailure)
        {
            return passwordHistoryEntry1.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    internal static async Task<Result> SetInitialPasswordAsync(
        HrDbContext db, UserManager<Employee> userManager, Employee employee, string password, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(employee.Email))
        {
            return Result.Failure(EmployeeErrors.EmailRequiredForAccess);
        }

        Error? complexityError = await PasswordComplexity.ValidateAsync(db, password, ct);
        if (complexityError is not null)
        {
            return Result.Failure(complexityError);
        }

        if (await userManager.HasPasswordAsync(employee))
        {
            await userManager.RemovePasswordAsync(employee);
        }

        IdentityResult addResult = await userManager.AddPasswordAsync(employee, password);
        return addResult.Succeeded
            ? Result.Success()
            : Result.Failure(EmployeeErrors.PasswordSetFailed(string.Join("; ", addResult.Errors.Select(e => e.Description))));
    }
}

/// <summary>The generated-password variant - the source's own current UI uses only this one
/// (its doc comment: "Both remain callable; the UI (V6) uses only this one now"). The plaintext
/// is returned on success only; a failure anywhere (email missing, complexity re-check, Identity
/// rejection) discards it - there is never a state where a password was produced but access was
/// not actually granted.</summary>
internal sealed class GrantEmployeeAccessWithGeneratedPasswordValidator : AbstractValidator<GrantEmployeeAccessWithGeneratedPasswordCommand>
{
    public GrantEmployeeAccessWithGeneratedPasswordValidator() => RuleFor(c => c.EmployeeId).NotEmpty();
}

internal sealed class GrantEmployeeAccessWithGeneratedPasswordHandler(
    HrDbContext db, UserManager<Employee> userManager, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider,
    IEffectivePermissionService permissions)
    : ICommandHandler<GrantEmployeeAccessWithGeneratedPasswordCommand, string>
{
    public async Task<Result<string>> HandleAsync(GrantEmployeeAccessWithGeneratedPasswordCommand command, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, command.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return Result.Failure<string>(scoped.Error);
        }

        Employee? employee = await userManager.FindByIdAsync(command.EmployeeId.ToString());
        if (employee is null)
        {
            return Result.Failure<string>(EmployeeErrors.NotFound);
        }

        // RV1 (HR-H2): see GrantEmployeeAccessHandler - no re-grant, and G6 (N8).
        if (employee.HasSystemAccess)
        {
            return Result.Failure<string>(EmployeeErrors.AlreadyHasAccess);
        }

        Result withinActor = await PrivilegeGuard.EnsureTargetWithinActorAsync(permissions, currentUser, employee.Id, ct);
        if (withinActor.IsFailure)
        {
            return Result.Failure<string>(withinActor.Error);
        }

        if (string.IsNullOrWhiteSpace(employee.Email))
        {
            return Result.Failure<string>(EmployeeErrors.EmailRequiredForAccess);
        }

        string password = await PasswordComplexity.GenerateAsync(db, ct);

        Result setPassword = await GrantEmployeeAccessHandler.SetInitialPasswordAsync(db, userManager, employee, password, ct);
        if (setPassword.IsFailure)
        {
            return Result.Failure<string>(setPassword.Error);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        employee.GrantAccess(now);
        db.Outbox().Enqueue(new IntegrationEvents.EmployeeAccessGranted(Guid.NewGuid(), now, employee.Id)); // RV6 (HR-L1)
        Result<PasswordHistoryEntry> passwordHistoryEntry2 = PasswordHistoryEntry.Record(employee.Id, employee.PasswordHash!, now).AddTo(db.PasswordHistory);
        if (passwordHistoryEntry2.IsFailure)
        {
            return passwordHistoryEntry2.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(password);
    }
}
