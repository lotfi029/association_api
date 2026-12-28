using System.Globalization;
using BuildingBlocks.Messaging;
using Hr.Contracts.Permissions;
using Hr.Domain;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Permissions;

/// <summary>HR.Employees.AssignPermissions. System-wide, not scoped to a manager's own
/// department - matches the source; there is no per-manager notion of "overrides expiring soon"
/// anywhere in the plan.</summary>
internal sealed class GetExpiringOverridesHandler(HrDbContext db, TimeProvider timeProvider)
    : IQueryHandler<GetExpiringOverridesQuery, IReadOnlyList<ExpiringOverride>>
{
    private const int DefaultExpiringSoonDays = 7;

    public async Task<Result<IReadOnlyList<ExpiringOverride>>> HandleAsync(GetExpiringOverridesQuery query, CancellationToken ct = default)
    {
        string? raw = await db.Settings
            .Where(s => s.Key == SettingKeys.PermissionsExpiringSoonDays)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
        // FIX-9 review response: CultureInfo.InvariantCulture - settings are written invariant,
        // read under a request culture that defaults to ar (B3); see GetPasswordPolicyHandler's
        // identical fix.
        int days = int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : DefaultExpiringSoonDays;

        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset horizon = now.AddDays(days);

        List<ExpiringOverride> expiring = await db.UserPermissionOverrides
            .Where(o => o.ExpiresAt != null && o.ExpiresAt > now && o.ExpiresAt <= horizon)
            .OrderBy(o => o.ExpiresAt).ThenBy(o => o.Id) // exceptions made together end together
            .Select(o => new ExpiringOverride(
                o.UserId, o.Permission, o.IsGranted, o.ExpiresAt!.Value, o.User.FirstNameAr + " " + o.User.LastNameAr, o.Reason))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<ExpiringOverride>>(expiring);
    }
}
