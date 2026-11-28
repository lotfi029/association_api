using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Settings;
using Hr.Domain;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Settings;

/// <summary>FIX-I4: the seven keys, their defaults (the ones every reader already falls back to) and their parsing - one
/// place for the settings page. Values are written invariant (FIX-9), booleans as <c>true</c> / <c>false</c>.</summary>
internal static class PasswordPolicyKeys
{
    public const int MinLengthFloor = 6;
    public const int MinLengthCeiling = 128;
    public const int MaxAgeCeiling = 3650;
    public const int HistoryCeiling = 24;

    public static readonly string[] All =
    [
        SettingKeys.SecurityPasswordMinLength, SettingKeys.SecurityPasswordRequireUppercase, SettingKeys.SecurityPasswordRequireLowercase,
        SettingKeys.SecurityPasswordRequireDigit, SettingKeys.SecurityPasswordRequireSymbol, SettingKeys.SecurityPasswordMaxAgeDays,
        SettingKeys.SecurityPasswordHistoryCount,
    ];

    public static int Int(Dictionary<string, string> s, string key, int fallback) =>
        s.TryGetValue(key, out string? v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : fallback;

    public static bool Bool(Dictionary<string, string> s, string key, bool fallback) =>
        s.TryGetValue(key, out string? v) && bool.TryParse(v, out bool b) ? b : fallback;
}

/// <summary>FIX-I4 - Settings.View. The current password policy from the <c>Security.Password*</c> rows (the readers'
/// defaults when a row is missing).</summary>
internal sealed class GetPasswordPolicyHandler(HrDbContext db, IEmployeeDirectory employees) : IQueryHandler<GetPasswordPolicyQuery, PasswordPolicy>
{
    public async Task<Result<PasswordPolicy>> HandleAsync(GetPasswordPolicyQuery query, CancellationToken ct = default)
    {
        var rows = await db.Settings.AsNoTracking().Where(s => PasswordPolicyKeys.All.Contains(s.Key))
            .Select(s => new { s.Key, s.Value, s.ModifiedAt, s.ModifiedBy }).ToListAsync(ct);
        var s = rows.ToDictionary(r => r.Key, r => r.Value);
        var last = rows.Where(r => r.ModifiedAt != null).OrderByDescending(r => r.ModifiedAt).FirstOrDefault();
        string? by = last?.ModifiedBy is Guid id && id != Guid.Empty
            ? (await employees.GetAsync([id], ct)).Select(e => e.FullNameAr).FirstOrDefault()
            : null;
        return Result.Success(new PasswordPolicy(
            PasswordPolicyKeys.Int(s, SettingKeys.SecurityPasswordMinLength, 8),
            PasswordPolicyKeys.Bool(s, SettingKeys.SecurityPasswordRequireUppercase, false),
            PasswordPolicyKeys.Bool(s, SettingKeys.SecurityPasswordRequireLowercase, false),
            PasswordPolicyKeys.Bool(s, SettingKeys.SecurityPasswordRequireDigit, false),
            PasswordPolicyKeys.Bool(s, SettingKeys.SecurityPasswordRequireSymbol, false),
            PasswordPolicyKeys.Int(s, SettingKeys.SecurityPasswordMaxAgeDays, 90),
            PasswordPolicyKeys.Int(s, SettingKeys.SecurityPasswordHistoryCount, 5),
            last?.ModifiedAt, by));
    }
}

internal sealed class UpdatePasswordPolicyValidator : AbstractValidator<UpdatePasswordPolicyCommand>
{
    public UpdatePasswordPolicyValidator()
    {
        RuleFor(c => c.MinLength).InclusiveBetween(PasswordPolicyKeys.MinLengthFloor, PasswordPolicyKeys.MinLengthCeiling)
            .WithMessage($"أقل طول لكلمة المرور بين {PasswordPolicyKeys.MinLengthFloor} و{PasswordPolicyKeys.MinLengthCeiling} حرفًا.");
        RuleFor(c => c.MaxAgeDays).InclusiveBetween(0, PasswordPolicyKeys.MaxAgeCeiling)
            .WithMessage($"مدة صلاحية كلمة المرور بين 0 (لا تنتهي) و{PasswordPolicyKeys.MaxAgeCeiling} يومًا.");
        RuleFor(c => c.HistoryCount).InclusiveBetween(0, PasswordPolicyKeys.HistoryCeiling)
            .WithMessage($"عدد كلمات المرور السابقة الممنوع تكرارها بين 0 و{PasswordPolicyKeys.HistoryCeiling}.");
        RuleFor(c => c).Must(c => (c.RequireUppercase ? 1 : 0) + (c.RequireLowercase ? 1 : 0) + (c.RequireDigit ? 1 : 0) + (c.RequireSymbol ? 1 : 0) <= c.MinLength)
            .WithName(nameof(UpdatePasswordPolicyCommand.MinLength))
            .WithMessage("أقل طول لكلمة المرور لا يكفي لأنواع الأحرف المطلوبة.");
    }
}

/// <summary>FIX-I4 - Settings.Update. Writes the seven <c>Security.Password*</c> rows in one save (a missing row is seeded
/// first - the <c>SettingsSeeder</c> category). Each changed row writes its own audit row; the new values apply to the next
/// change / reset / grant (existing passwords are not re-checked).</summary>
internal sealed class UpdatePasswordPolicyHandler(HrDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<UpdatePasswordPolicyCommand>
{
    public async Task<Result> HandleAsync(UpdatePasswordPolicyCommand command, CancellationToken ct = default)
    {
        Dictionary<string, string> wanted = new()
        {
            [SettingKeys.SecurityPasswordMinLength] = command.MinLength.ToString(CultureInfo.InvariantCulture),
            [SettingKeys.SecurityPasswordRequireUppercase] = command.RequireUppercase ? "true" : "false",
            [SettingKeys.SecurityPasswordRequireLowercase] = command.RequireLowercase ? "true" : "false",
            [SettingKeys.SecurityPasswordRequireDigit] = command.RequireDigit ? "true" : "false",
            [SettingKeys.SecurityPasswordRequireSymbol] = command.RequireSymbol ? "true" : "false",
            [SettingKeys.SecurityPasswordMaxAgeDays] = command.MaxAgeDays.ToString(CultureInfo.InvariantCulture),
            [SettingKeys.SecurityPasswordHistoryCount] = command.HistoryCount.ToString(CultureInfo.InvariantCulture),
        };
        Guid by = Guid.TryParse(currentUser.UserId, out Guid g) ? g : Guid.Empty;
        DateTimeOffset now = timeProvider.GetUtcNow();
        Dictionary<string, Setting> rows = await db.Settings.Where(s => PasswordPolicyKeys.All.Contains(s.Key)).ToDictionaryAsync(s => s.Key, ct);
        foreach ((string key, string value) in wanted)
        {
            if (!rows.TryGetValue(key, out Setting? row))
            {
                Result<Setting> seeded = Setting.Seed(key, value, "Security");
                if (seeded.IsFailure)
                {
                    return seeded;
                }

                db.Settings.Add(seeded.Value!);
                continue;
            }

            if (row.Value == value)
            {
                continue;
            }

            Result set = row.SetValue(value, by, now);
            if (set.IsFailure)
            {
                return set;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
