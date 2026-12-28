using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Hr.Contracts;
using Hr.Contracts.Permissions;
using Hr.Domain;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Permissions;

/// <summary>Which exceptions end soon: the one rule of the notice and of <c>ExceptionEndsAt</c> in the employees list
/// (association_docs#182). Who may read them is the caller's check.</summary>
internal static class ExpiringSoon
{
    private const int DefaultDays = 7;

    /// <summary>The notice period, in days.</summary>
    public static async Task<int> NoticeDaysAsync(HrDbContext db, CancellationToken ct)
    {
        string? raw = await db.Settings
            .Where(s => s.Key == SettingKeys.PermissionsExpiringSoonDays)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
        // FIX-9 review response: CultureInfo.InvariantCulture - settings are written invariant,
        // read under a request culture that defaults to ar (B3); see GetPasswordPolicyHandler's
        // identical fix.
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : DefaultDays;
    }

    /// <summary>The exceptions still live at <paramref name="now"/> that end within <paramref name="days"/> days.</summary>
    public static IQueryable<UserPermissionOverride> Of(HrDbContext db, DateTimeOffset now, int days)
    {
        DateTimeOffset horizon = now.AddDays(days);
        return db.UserPermissionOverrides.Where(o => o.ExpiresAt != null && o.ExpiresAt > now && o.ExpiresAt <= horizon);
    }
}

/// <summary>HR.Employees.AssignPermissions. Scoped via <c>ApplyScope</c>, by the same permission as the permission map: a row
/// carries the person's name and the reason (association_docs#180), so a department manager gets only the people of the
/// departments they manage. A caller with no scope limit gets everyone.</summary>
internal sealed class GetExpiringOverridesHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, TimeProvider timeProvider)
    : IQueryHandler<GetExpiringOverridesQuery, IReadOnlyList<ExpiringOverride>>
{
    public async Task<Result<IReadOnlyList<ExpiringOverride>>> HandleAsync(GetExpiringOverridesQuery query, CancellationToken ct = default)
    {
        int days = await ExpiringSoon.NoticeDaysAsync(db, ct);

        IQueryable<Employee> visible = db.Users.ApplyScope(currentUser, employeeContext, HrPermissions.Employees.View);

        List<ExpiringOverride> expiring = await ExpiringSoon.Of(db, timeProvider.GetUtcNow(), days)
            .Where(o => visible.Any(e => e.Id == o.UserId))
            .OrderBy(o => o.ExpiresAt).ThenBy(o => o.Id) // exceptions made together end together
            .Select(o => new ExpiringOverride(
                o.UserId, o.Permission, o.IsGranted, o.ExpiresAt!.Value, o.User.FirstNameAr + " " + o.User.LastNameAr, o.Reason))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<ExpiringOverride>>(expiring);
    }
}
