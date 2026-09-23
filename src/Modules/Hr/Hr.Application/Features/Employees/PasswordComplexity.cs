using System.Globalization;
using Hr.Domain;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Employees;

/// <summary>
/// FR-ACT-005's live complexity check, for the two admin-set-password paths (Grant, Reset) -
/// duplicated from H3's own private <c>ChangePasswordHandler.PasswordPolicy</c>/H7's
/// <c>GetPasswordPolicyHandler</c> reader rather than extracted into one shared type, matching
/// H7's own already-recorded precedent: a small, contained duplication is preferred over touching
/// H3's already-verified, committed handler for a change with no functional benefit. Complexity
/// only, no password-history check - the source's own `CheckComplexityAsync` does not check
/// history for admin-set passwords either (a brand-new employee has none yet; an admin resetting
/// someone else's password is not the same operation as that person changing their own).
/// </summary>
internal static class PasswordComplexity
{
    public static async Task<Error?> ValidateAsync(HrDbContext db, string password, CancellationToken ct)
    {
        Dictionary<string, string> settings = await db.Settings
            .Where(s => s.Key.StartsWith("Security.Password"))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);

        int minLength = ReadInt(settings, SettingKeys.SecurityPasswordMinLength, 8);
        bool requireUppercase = ReadBool(settings, SettingKeys.SecurityPasswordRequireUppercase, false);
        bool requireLowercase = ReadBool(settings, SettingKeys.SecurityPasswordRequireLowercase, false);
        bool requireDigit = ReadBool(settings, SettingKeys.SecurityPasswordRequireDigit, false);
        bool requireSymbol = ReadBool(settings, SettingKeys.SecurityPasswordRequireSymbol, false);

        if (password.Length < minLength)
        {
            return Error.BadRequest("Password.TooShort", $"Password must be at least {minLength} characters.");
        }

        if (requireUppercase && !password.Any(char.IsUpper))
        {
            return Error.BadRequest("Password.RequiresUppercase", "Password must contain an uppercase letter.");
        }

        if (requireLowercase && !password.Any(char.IsLower))
        {
            return Error.BadRequest("Password.RequiresLowercase", "Password must contain a lowercase letter.");
        }

        if (requireDigit && !password.Any(char.IsDigit))
        {
            return Error.BadRequest("Password.RequiresDigit", "Password must contain a digit.");
        }

        if (requireSymbol && password.All(char.IsLetterOrDigit))
        {
            return Error.BadRequest("Password.RequiresSymbol", "Password must contain a symbol.");
        }

        return null;
    }

    /// <summary>Crypto-random, guarantees one character per required category then shuffles,
    /// excludes visually-ambiguous glyphs (0/O, 1/l/I) - matches the source's own generator
    /// shape. Always at least 12 characters even if the live policy allows shorter.</summary>
    public static async Task<string> GenerateAsync(HrDbContext db, CancellationToken ct)
    {
        Dictionary<string, string> settings = await db.Settings
            .Where(s => s.Key.StartsWith("Security.Password"))
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);

        int length = Math.Max(12, ReadInt(settings, SettingKeys.SecurityPasswordMinLength, 8));
        bool requireUppercase = ReadBool(settings, SettingKeys.SecurityPasswordRequireUppercase, false);
        bool requireLowercase = ReadBool(settings, SettingKeys.SecurityPasswordRequireLowercase, false);
        bool requireDigit = ReadBool(settings, SettingKeys.SecurityPasswordRequireDigit, false);
        bool requireSymbol = ReadBool(settings, SettingKeys.SecurityPasswordRequireSymbol, false);

        const string uppers = "ABCDEFGHJKLMNPQRSTUVWXYZ"; // no I/O
        const string lowers = "abcdefghijkmnopqrstuvwxyz"; // no l
        const string digits = "23456789"; // no 0/1
        const string symbols = "!@#$%^&*-_=+";
        string all = uppers + lowers + digits + symbols;

        var chars = new List<char>(length);
        if (requireUppercase)
        {
            chars.Add(RandomChar(uppers));
        }

        if (requireLowercase)
        {
            chars.Add(RandomChar(lowers));
        }

        if (requireDigit)
        {
            chars.Add(RandomChar(digits));
        }

        if (requireSymbol)
        {
            chars.Add(RandomChar(symbols));
        }

        while (chars.Count < length)
        {
            chars.Add(RandomChar(all));
        }

        // Fisher-Yates, System.Random is fine here - shuffling already-crypto-random characters,
        // not generating the entropy itself.
        Random rng = Random.Shared;
        for (int i = chars.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        string password = new(chars.ToArray());

        // Regenerating on a failed defensive re-check is exceptionally unlikely given the
        // construction above always satisfies every required category - a `while` guards it
        // without pretending the loop body needs to be more than a formality.
        while (await ValidateAsync(db, password, ct) is not null)
        {
            password = new string([.. chars.OrderBy(_ => Random.Shared.Next())]);
        }

        return password;
    }

    private static char RandomChar(string alphabet) => alphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(alphabet.Length)];

    /// <summary>FIX-9: <c>CultureInfo.InvariantCulture</c> - see <c>LeavePolicyValidation</c>'s
    /// identical fix for the full reasoning (settings are written invariant, read under a request
    /// culture that defaults to <c>ar</c>).</summary>
    private static int ReadInt(Dictionary<string, string> settings, string key, int fallback) =>
        settings.TryGetValue(key, out string? raw)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : fallback;

    private static bool ReadBool(Dictionary<string, string> settings, string key, bool fallback) =>
        settings.TryGetValue(key, out string? raw) && bool.TryParse(raw, out bool value) ? value : fallback;
}
