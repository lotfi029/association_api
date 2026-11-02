using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Hr.Contracts.Policy;
using Hr.Domain;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Policy;

/// <summary>Matches Association's own <c>UpdatePasswordPolicySettingsCommand</c> range checks
/// exactly: <c>MinLength</c> 1-128, <c>HistoryCount</c> 0-24, <c>MaxAgeDays</c> non-negative (0 =
/// never expires).</summary>
internal sealed class UpdatePasswordPolicyValidator : AbstractValidator<UpdatePasswordPolicyCommand>
{
    public UpdatePasswordPolicyValidator()
    {
        RuleFor(c => c.Settings.MinLength).InclusiveBetween(1, 128);
        RuleFor(c => c.Settings.HistoryCount).InclusiveBetween(0, 24);
        RuleFor(c => c.Settings.MaxAgeDays).GreaterThanOrEqualTo(0);
    }
}

/// <summary>
/// Identity.PasswordPolicy.Update. Takes effect on the very next password set - nothing captures
/// these values at startup (FR-ACT-005's "configurable by Admin" requirement,
/// <c>ChangePasswordHandler</c>'s own doc comment from H3).
/// </summary>
internal sealed class UpdatePasswordPolicyHandler(HrDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<UpdatePasswordPolicyCommand>
{
    public async Task<Result> HandleAsync(UpdatePasswordPolicyCommand command, CancellationToken ct = default)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        var actorId = Guid.Parse(currentUser.UserId!);
        PasswordPolicySettings s = command.Settings;

        (string Key, string Value)[] values =
        [
            (SettingKeys.SecurityPasswordMinLength, s.MinLength.ToString()),
            (SettingKeys.SecurityPasswordRequireUppercase, s.RequireUppercase.ToString()),
            (SettingKeys.SecurityPasswordRequireLowercase, s.RequireLowercase.ToString()),
            (SettingKeys.SecurityPasswordRequireDigit, s.RequireDigit.ToString()),
            (SettingKeys.SecurityPasswordRequireSymbol, s.RequireSymbol.ToString()),
            (SettingKeys.SecurityPasswordHistoryCount, s.HistoryCount.ToString()),
            (SettingKeys.SecurityPasswordMaxAgeDays, s.MaxAgeDays.ToString()),
        ];

        Dictionary<string, Setting> existing = await db.Settings
            .Where(row => row.Key.StartsWith("Security.Password"))
            .ToDictionaryAsync(row => row.Key, ct);

        foreach ((string key, string value) in values)
        {
            if (existing.TryGetValue(key, out Setting? row))
            {
                Result setValueResult = row.SetValue(value, actorId, now);
                if (setValueResult.IsFailure)
                {
                    return setValueResult.Error;
                }

            }
            else
            {
                // Tolerates a database that hasn't run H6's SettingsSeeder yet - same resilience
                // GetPasswordPolicyHandler's own fallback-defaults give the read side.
                Result<Setting> setting1 = Setting.Seed(key, value, "Security").AddTo(db.Settings);
                if (setting1.IsFailure)
                {
                    return setting1.Error;
                }

            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
