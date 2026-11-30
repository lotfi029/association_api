using System.Globalization;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Auth;
using Hr.Domain;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SharedKernel;

namespace Hr.Application.Features.Auths;

internal sealed class LoginValidator : AbstractValidator<LoginCommand>
{
    public LoginValidator()
    {
        RuleFor(c => c.UserNameOrEmail).NotEmpty();
        RuleFor(c => c.Password).NotEmpty();
    }
}

/// <summary>
/// FR-LOG-001..008, trimmed of the attendance gate (FR-LOG-003..006, out of scope - see H1's
/// LoginAccessEvaluator finding). What survives, in the order Association's own LoginService
/// checks them (its comments are the source for this ordering, read in full before writing this):
/// lookup, lockout, password, system access, employment status, password age. No
/// <see cref="Hr.Contracts.IEmployeeContext"/>/scope decorator applies - pre-authentication,
/// there is no caller identity yet.
/// <para>
/// <b>The failed-attempt counter is written through a fresh DI scope, not <c>userManager</c>.</b>
/// Same reasoning as <c>RefreshTokenHandler</c>'s reuse-detection branch (read that one first):
/// <see cref="BuildingBlocks.Behaviors.DomainEventDispatchDecorator{TContext}"/> rolls back the
/// ambient transaction on this handler's own <c>Result.Failure</c>, and a rejected password is
/// exactly that - so <c>AccessFailedAsync</c> on the ambient <c>userManager</c> would silently
/// never persist, and FR-ACT-007's lockout would never trip no matter how many wrong passwords
/// were tried. Confirmed by hand: <c>AccessFailedCount</c> stayed 0 in the database after a
/// failed login, every time, until this was isolated.
/// </para>
/// </summary>
internal sealed class LoginHandler(
    HrDbContext db,
    UserManager<Employee> userManager,
    IJwtProvider jwtProvider,
    IOptions<AuthSessionOptions> sessionOptions,
    TimeProvider timeProvider,
    IServiceScopeFactory scopeFactory) : ICommandHandler<LoginCommand, AuthTokenResponse>
{
    /// <summary>A well-formed ASP.NET Identity v3 hash that no password matches. Exists only so
    /// the unknown-user path costs the same PBKDF2 work as the known-user path - an unknown user
    /// returning before any password work makes the login form an "is this person an employee
    /// here?" timing oracle. Not a credential; verification against it always fails.</summary>
    private const string DummyPasswordHash =
        "AQAAAAIAAYagAAAAEL3FQnKQ4Zc7VYb1bqQ8nQZ5rJ3xK1sT0wR9vN2mP7dL4gH6uX8aC5eF0iB3oS1yQw==";

    public async Task<Result<AuthTokenResponse>> HandleAsync(LoginCommand command, CancellationToken ct = default)
    {
        string input = command.UserNameOrEmail.Trim();
        DateTimeOffset now = timeProvider.GetUtcNow();
        AuthSessionOptions options = sessionOptions.Value;
        string throttleKey = LoginThrottle.KeyFor(command.ClientIp);

        // SEC-3: an address that failed too often is refused with the same answer and the same work.
        if (await LoginThrottle.IsBlockedAsync(db, throttleKey, now, ct))
        {
            _ = new PasswordHasher<object>().VerifyHashedPassword(new object(), DummyPasswordHash, command.Password);
            return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidCredentials);
        }

        // 1. FR-LOG-001: lookup by UserName or Email.
        Employee? employee = await userManager.FindByNameAsync(input) ?? await userManager.FindByEmailAsync(input);
        if (employee is null)
        {
            _ = new PasswordHasher<object>().VerifyHashedPassword(new object(), DummyPasswordHash, command.Password);
            await LoginThrottle.RecordFailureAsync(scopeFactory, throttleKey, now, options, ct);
            return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidCredentials);
        }

        // 2. Lockout BEFORE the password check - a locked account must not reveal whether the
        // password was right. FIX-2 (Part E): returns the same generic InvalidCredentials as the
        // unknown-user branch above, not the distinct AccountLocked this used to return - a caller
        // who does not already know the password should not be able to tell "no such user" apart
        // from "this account exists and is locked" (both a user-enumeration leak and, since this
        // branch used to return before doing any PBKDF2 work, a timing side-channel against the
        // unknown-user branch above). The dummy-hash work runs here too, for the same timing
        // reason. AccountLocked stays distinct post-authentication (RefreshTokenHandler) - a caller
        // presenting a valid refresh token has already proven possession of a secret stronger than
        // a guessed password, so there is nothing left to enumerate.
        if (await userManager.IsLockedOutAsync(employee))
        {
            _ = new PasswordHasher<object>().VerifyHashedPassword(new object(), DummyPasswordHash, command.Password);
            await LoginThrottle.RecordFailureAsync(scopeFactory, throttleKey, now, options, ct);
            return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidCredentials);
        }

        // RV6 (HR-L7): an employee who was never granted access has no hash, and CheckPasswordAsync returns at once - with
        // sequential EMP_#### usernames, the response time told which numbers exist. The same dummy PBKDF2 work as above.
        // It returns here, before AccessFailedAsync: such an account also has no security stamp (created outside
        // UserManager.CreateAsync), and Identity's update then threw - a 500 for "wrong password" (found by proof rv6 13).
        // There is no password to guess, so there is nothing for the lockout counter to protect.
        if (employee.PasswordHash is null)
        {
            _ = new PasswordHasher<object>().VerifyHashedPassword(new object(), DummyPasswordHash, command.Password);
            await LoginThrottle.RecordFailureAsync(scopeFactory, throttleKey, now, options, ct);
            return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidCredentials);
        }

        // 3. Password - via UserManager/IPasswordHasher<Employee>, rehash-on-verify included.
        bool passwordOk = await userManager.CheckPasswordAsync(employee, command.Password);
        if (!passwordOk)
        {
            using IServiceScope scope = scopeFactory.CreateScope();
            UserManager<Employee> isolatedUserManager = scope.ServiceProvider.GetRequiredService<UserManager<Employee>>();
            Employee? isolatedEmployee = await isolatedUserManager.FindByIdAsync(employee.Id.ToString());
            if (isolatedEmployee is not null)
            {
                await isolatedUserManager.AccessFailedAsync(isolatedEmployee);
            }

            await LoginThrottle.RecordFailureAsync(scopeFactory, throttleKey, now, options, ct);

            return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidCredentials);
        }

        await userManager.ResetAccessFailedCountAsync(employee);

        // 4. FR-ACT-004: access.
        if (!employee.HasSystemAccess)
        {
            return Result.Failure<AuthTokenResponse>(AuthErrors.AccessRevoked);
        }

        // 5. FR-ACT-004: employment status.
        if (employee.EmploymentStatus != EmploymentStatus.Active)
        {
            return Result.Failure<AuthTokenResponse>(AuthErrors.EmployeeInactive);
        }

        // 6. FR-ACT-005: password age. A null PasswordChangedAt (never changed since creation)
        // means nothing to expire against yet. W3: a naturally expired password no longer refuses
        // the sign-in outright - it marks MustChangePassword instead and lets it through, the
        // same recoverable shape an admin-issued temporary password already has. Refusing it here
        // left no way back: /change-password itself requires authentication, so a password that
        // expired on its own could brick the account short of an admin reset.
        int maxAgeDays = await ReadPasswordMaxAgeDaysAsync(ct);
        if (maxAgeDays > 0 && employee.PasswordChangedAt is { } changedAt
            && (now - changedAt).TotalDays >= maxAgeDays)
        {
            employee.MarkPasswordReset(now);
        }

        // Attendance gate (FR-LOG-003..006) does not exist in this port - see H1's
        // LoginAccessEvaluator finding, CLAUDE.md.

        employee.RecordSuccessfulLogin(now);

        IList<string> roles = await userManager.GetRolesAsync(employee);
        (string accessToken, DateTimeOffset accessExpiresAt) = await jwtProvider.GenerateTokenAsync(employee, roles, ct);

        // SEC-3: a sign-in starts a new session (one work day at most). The start is kept to whole
        // seconds so the session end reads the same after a round trip through the database
        // (PostgreSQL stores microseconds, .NET ticks are 100 ns).
        DateTimeOffset sessionStart = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        (string rawRefreshToken, RefreshToken refreshToken) = RefreshTokenIssuer.Issue(
            employee.Id, now, options, employee.SecurityStamp ?? string.Empty, Guid.CreateVersion7(), sessionStart);
        db.RefreshTokens.Add(refreshToken);

        await db.SaveChangesAsync(ct);

        return Result.Success(new AuthTokenResponse(
            accessToken, accessExpiresAt, rawRefreshToken, refreshToken.ExpiresAt,
            RefreshTokenIssuer.SessionEnd(sessionStart, options), employee.MustChangePassword));
    }

    private async Task<int> ReadPasswordMaxAgeDaysAsync(CancellationToken ct)
    {
        string? raw = await db.Settings
            .Where(s => s.Key == SettingKeys.SecurityPasswordMaxAgeDays)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);

        // Not yet seeded (H6) or unparseable - fail open to "no max age" rather than crash the
        // login path over a missing settings row; H6's seeder is what makes this a real limit.
        // FIX-9 review response: CultureInfo.InvariantCulture - settings are written invariant,
        // read under a request culture that defaults to ar (B3); see GetPasswordPolicyHandler's
        // identical fix.
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int days) ? days : 0;
    }
}
