using BuildingBlocks.Messaging;
using Hr.Contracts.Policy;
using Hr.Domain;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Policy;

/// <summary>Identity.PasswordPolicy.View. Reads the 7 <c>Security.Password*</c> rows H6 seeded -
/// same fallback-if-missing shape <c>ChangePasswordHandler</c> (H3) already uses for its own,
/// narrower read of the same keys, so a row H6 hasn't seeded yet (or a future session's fresh
/// database before H6 runs) still returns sane defaults rather than failing.</summary>
internal sealed class GetPasswordPolicyHandler(HrDbContext db) : IQueryHandler<GetPasswordPolicyQuery, PasswordPolicySettings>
{
    public async Task<Result<PasswordPolicySettings>> HandleAsync(GetPasswordPolicyQuery query, CancellationToken ct = default)
    {
        Dictionary<string, string> settings = await db.Settings
            .Where(s => s.Key.StartsWith("Security.Password"))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);

        return Result.Success(new PasswordPolicySettings(
            MinLength: ReadInt(settings, SettingKeys.SecurityPasswordMinLength, 8),
            RequireUppercase: ReadBool(settings, SettingKeys.SecurityPasswordRequireUppercase, false),
            RequireLowercase: ReadBool(settings, SettingKeys.SecurityPasswordRequireLowercase, false),
            RequireDigit: ReadBool(settings, SettingKeys.SecurityPasswordRequireDigit, false),
            RequireSymbol: ReadBool(settings, SettingKeys.SecurityPasswordRequireSymbol, false),
            HistoryCount: ReadInt(settings, SettingKeys.SecurityPasswordHistoryCount, 5),
            MaxAgeDays: ReadInt(settings, SettingKeys.SecurityPasswordMaxAgeDays, 0)));
    }

    private static int ReadInt(Dictionary<string, string> settings, string key, int fallback) =>
        settings.TryGetValue(key, out string? raw) && int.TryParse(raw, out int value) ? value : fallback;

    private static bool ReadBool(Dictionary<string, string> settings, string key, bool fallback) =>
        settings.TryGetValue(key, out string? raw) && bool.TryParse(raw, out bool value) ? value : fallback;
}
