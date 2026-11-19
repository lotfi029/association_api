namespace Hr.Domain;

/// <summary>
/// The <see cref="Setting.Key"/> strings this module reads and writes, in one place so H3's
/// readers, H6's seeder, and H7's Policy feature can never drift on the literal. Matches
/// Association's own key naming (<c>Security.*</c>) - not a behavioural port, just the same
/// vocabulary, since nothing else names these settings.
/// </summary>
internal static class SettingKeys
{
    public const string SecurityPasswordMaxAgeDays = "Security.PasswordMaxAgeDays";
    public const string SecurityPasswordMinLength = "Security.PasswordMinLength";
    public const string SecurityPasswordRequireUppercase = "Security.PasswordRequireUppercase";
    public const string SecurityPasswordRequireLowercase = "Security.PasswordRequireLowercase";
    public const string SecurityPasswordRequireDigit = "Security.PasswordRequireDigit";
    public const string SecurityPasswordRequireSymbol = "Security.PasswordRequireSymbol";
    public const string SecurityPasswordHistoryCount = "Security.PasswordHistoryCount";

    /// <summary>H5: how many days ahead <c>GetExpiringOverridesQuery</c> looks. Matches
    /// Association's own <c>Permissions.ExpiringSoonDays</c> key and default (7).</summary>
    public const string PermissionsExpiringSoonDays = "Permissions.ExpiringSoonDays";

    // HR-REDESIGN (2026-11): the three Files.* keys left with employee files; their rows stay in
    // hr.Settings (BR-007), nothing reads them.

    // HR-REDESIGN (2026-11): the three Leave.* keys left with the leave feature; their rows stay
    // in hr.Settings (BR-007), nothing reads them.
}
