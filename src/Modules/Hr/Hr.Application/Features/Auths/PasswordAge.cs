using System.Globalization;
using Hr.Domain;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Hr.Application.Features.Auths;

/// <summary>How long a password lasts: the one read of the sign-in, which ends an old one, and of the notification before it ends.</summary>
internal static class PasswordAge
{
    /// <summary>In days; 0 = a password never ends.</summary>
    public static async Task<int> MaxDaysAsync(HrDbContext db, CancellationToken ct)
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
