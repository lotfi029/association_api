using System.Globalization;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Hr.Contracts.Auth;
using Hr.Domain;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Auths;

internal sealed class ChangePasswordValidator : AbstractValidator<ChangePasswordCommand>
{
    public ChangePasswordValidator()
    {
        RuleFor(c => c.CurrentPassword).NotEmpty();
        RuleFor(c => c.NewPassword).NotEmpty();
    }
}

/// <summary>
/// FR-ACT-005/006. <c>IdentityOptions.Password</c> is deliberately left permissive (see
/// <c>HrModule.Register</c>'s own comment) - this handler validates the new password against
/// <see cref="Setting"/> rows read live, so an admin's policy change (H7) takes effect on the
/// very next password set with no restart, exactly what FR-ACT-005's "configurable by Admin"
/// requires. Defaults (min length 8, no complexity requirements, history 5) match the FR's own
/// stated defaults and apply automatically before H6 seeds real rows.
/// <para>
/// AMS0002-exempt (SEC-2/B3): <see cref="ChangePasswordCommand.EmployeeId"/> is never bound from
/// the request - <c>AuthEndpoints.cs</c> resolves it from the CALLER's own authenticated claims
/// before constructing the command, so it can only ever name the caller. A scope check against a
/// value that is by construction always the caller's own id would always pass trivially; it is
/// not a gap the way the other 14 handlers this session scoped were.
/// </para>
/// </summary>
#pragma warning disable AMS0002
internal sealed class ChangePasswordHandler(
    HrDbContext db, UserManager<Employee> userManager, TimeProvider timeProvider) : ICommandHandler<ChangePasswordCommand>
{
    public async Task<Result> HandleAsync(ChangePasswordCommand command, CancellationToken ct = default)
    {
        Employee? employee = await userManager.FindByIdAsync(command.EmployeeId.ToString());
        if (employee is null)
        {
            return Result.Failure(EmployeeErrors.NotFound);
        }

        if (!await userManager.CheckPasswordAsync(employee, command.CurrentPassword))
        {
            return Result.Failure(AuthErrors.CurrentPasswordIncorrect);
        }

        PasswordPolicy policy = await ReadPolicyAsync(ct);
        Error? policyError = policy.Validate(command.NewPassword);
        if (policyError is not null)
        {
            return Result.Failure(policyError);
        }

        List<PasswordHistoryEntry> history = await db.PasswordHistory
            .Where(h => h.UserId == employee.Id)
            .OrderByDescending(h => h.CreatedAt)
            .Take(policy.HistoryCount)
            .ToListAsync(ct);

        var hasher = new PasswordHasher<Employee>();
        if (history.Any(h => hasher.VerifyHashedPassword(employee, h.PasswordHash, command.NewPassword)
                              != PasswordVerificationResult.Failed))
        {
            return Result.Failure(AuthErrors.PasswordReused);
        }

        IdentityResult changeResult = await userManager.ChangePasswordAsync(employee, command.CurrentPassword, command.NewPassword);
        if (!changeResult.Succeeded)
        {
            string description = string.Join("; ", changeResult.Errors.Select(e => e.Description));
            return Result.Failure(Error.BadRequest("Auth.PasswordRejected", description));
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        employee.CompletePasswordChange(now);
        Result<PasswordHistoryEntry> passwordHistoryEntry1 = PasswordHistoryEntry.Record(employee.Id, employee.PasswordHash!, now).AddTo(db.PasswordHistory);
        if (passwordHistoryEntry1.IsFailure)
        {
            return passwordHistoryEntry1.Error;
        }


        // A3: a stolen refresh token must not survive the very password change meant to evict an
        // attacker. UserManager.ChangePasswordAsync above already bumps SecurityStamp, which the
        // new stamp-snapshot check on refresh (RefreshTokenHandler) would eventually catch on its
        // own - this is the explicit, immediate half: every other active token is revoked outright
        // rather than left to fail lazily on its next use.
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

    private async Task<PasswordPolicy> ReadPolicyAsync(CancellationToken ct)
    {
        Dictionary<string, string> settings = await db.Settings
            .Where(s => s.Key.StartsWith("Security.Password"))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);

        return new PasswordPolicy(
            MinLength: ReadInt(settings, SettingKeys.SecurityPasswordMinLength, 8),
            RequireUppercase: ReadBool(settings, SettingKeys.SecurityPasswordRequireUppercase, false),
            RequireLowercase: ReadBool(settings, SettingKeys.SecurityPasswordRequireLowercase, false),
            RequireDigit: ReadBool(settings, SettingKeys.SecurityPasswordRequireDigit, false),
            RequireSymbol: ReadBool(settings, SettingKeys.SecurityPasswordRequireSymbol, false),
            HistoryCount: ReadInt(settings, SettingKeys.SecurityPasswordHistoryCount, 5));
    }

    /// <summary>FIX-9 review response: <c>CultureInfo.InvariantCulture</c> - see
    /// <c>GetPasswordPolicyHandler.ReadInt</c>'s identical fix; both read the same
    /// <c>Security.Password*</c> settings and must parse them the same way.</summary>
    private static int ReadInt(Dictionary<string, string> settings, string key, int fallback) =>
        settings.TryGetValue(key, out string? raw)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : fallback;

    private static bool ReadBool(Dictionary<string, string> settings, string key, bool fallback) =>
        settings.TryGetValue(key, out string? raw) && bool.TryParse(raw, out bool value) ? value : fallback;
}
#pragma warning restore AMS0002

/// <summary>FR-ACT-005's five configurable rules, resolved once per change from live
/// <see cref="Setting"/> rows (see <see cref="ChangePasswordHandler.ReadPolicyAsync"/>) - never
/// captured at startup, so an admin's change (H7) takes effect on the very next password set.</summary>
internal sealed record PasswordPolicy(
    int MinLength, bool RequireUppercase, bool RequireLowercase, bool RequireDigit, bool RequireSymbol, int HistoryCount)
{
    public Error? Validate(string password)
    {
        if (password.Length < MinLength)
        {
            return Error.BadRequest("Auth.PasswordTooShort", "Password must be at least {0} characters.") with
            {
                Args = [MinLength.ToString(CultureInfo.InvariantCulture)],
            };
        }

        if (RequireUppercase && !password.Any(char.IsUpper))
        {
            return Error.BadRequest("Auth.PasswordRequiresUppercase", "Password must contain an uppercase letter.");
        }

        if (RequireLowercase && !password.Any(char.IsLower))
        {
            return Error.BadRequest("Auth.PasswordRequiresLowercase", "Password must contain a lowercase letter.");
        }

        if (RequireDigit && !password.Any(char.IsDigit))
        {
            return Error.BadRequest("Auth.PasswordRequiresDigit", "Password must contain a digit.");
        }

        if (RequireSymbol && password.All(char.IsLetterOrDigit))
        {
            return Error.BadRequest("Auth.PasswordRequiresSymbol", "Password must contain a symbol.");
        }

        return null;
    }
}
