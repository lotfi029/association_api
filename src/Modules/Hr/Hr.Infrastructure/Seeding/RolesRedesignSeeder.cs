using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Persistence;
using Hr.Contracts;
using Hr.Domain;
using Hr.Domain.Identity;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// RR (2026-12): <c>Seed.RolesRedesignV1</c>, once, in one transaction. Runs after every older role step, so a fresh database
/// and an upgraded one end with the same role claims.
/// <list type="number">
/// <item>Creates the four new roles.</item>
/// <item>Sets each default role's Arabic name, description and permissions to <see cref="RoleCatalog"/> (RR-D1: a reset; the
/// owner read the admin edits before the release).</item>
/// <item>Gives whoever holds InventoryManager also BeneficiariesManager and SponsorshipOfficer, so nobody loses work.</item>
/// <item>Gives the three module settings permissions to every other role, user claim and Granted override that holds
/// <c>Settings.Update</c>; a Denied one becomes a Deny of the three (RR-D2).</item>
/// <item>Gives everyone whose rights changed a new security stamp, so a live session picks the change up.</item>
/// </list>
/// A default role an admin renamed or deleted is skipped. So is a new role whose code name an admin already used: that role is
/// theirs, not ours. If it is one of the two that take over from InventoryManager, InventoryManager keeps what it has too -
/// resetting it would take work away with nothing to replace it. The marker's description names every skipped role.
/// </summary>
internal static partial class RolesRedesignSeeder
{
    private const string Marker = "Seed.RolesRedesignV1";
    private const string MarkerCategory = "Seed";
    private const int MaxDescription = 500;
    private const string OverrideReason = "إعادة تصميم الأدوار: امتداد للاستثناء على «تعديل الإعدادات» بعد فصل إعدادات الوحدات";

    private static readonly string[] NewRoles =
    [
        RolesRedesignNames.Auditor, RolesRedesignNames.BeneficiaryOfficer,
        RolesRedesignNames.BeneficiariesManager, RolesRedesignNames.SponsorshipOfficer,
    ];

    /// <summary>The two roles that take over the beneficiary and sponsorship work of InventoryManager.</summary>
    private static readonly string[] Successors = [RolesRedesignNames.BeneficiariesManager, RolesRedesignNames.SponsorshipOfficer];

    private static readonly string[] ModuleSettings =
        ["Beneficiaries.Settings.Manage", "Inventory.Settings.Manage", "Finance.Settings.Manage"];

    public static async Task SeedAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, IPermissionRegistry registry, TimeProvider timeProvider, ILogger logger,
        CancellationToken ct)
    {
        if (await db.Settings.AnyAsync(s => s.Key == Marker, ct))
        {
            return;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

        List<string> skipped = await CreateNewRolesAsync(roleManager);
        if (Successors.Any(skipped.Contains))
        {
            skipped.Add(InventoryRoleNames.InventoryManager);
        }

        // RoleClaimSeeder already brought these two up to the catalog earlier in this same start.
        HashSet<Guid> changedRoles = [];
        int reset = 0;
        foreach (DefaultRole definition in RoleCatalog.All.Where(d => !skipped.Contains(d.Name)))
        {
            AppRole? role = await roleManager.FindByNameAsync(definition.Name);
            if (role is null)
            {
                skipped.Add(definition.Name);
                continue;
            }

            role.UpdateDetails(definition.NameAr, definition.Description);
            bool changed = await ResetClaimsAsync(db, role.Id, RoleCatalog.PermissionsOf(definition, registry), ct);
            if (changed || definition.Name is SystemRoleNames.Admin or SystemRoleNames.HR)
            {
                changedRoles.Add(role.Id);
            }

            reset++;
        }

        await db.SaveChangesAsync(ct);

        HashSet<Guid> changedUsers = [];
        int moved = skipped.Contains(InventoryRoleNames.InventoryManager) ? 0 : await GiveSuccessorsAsync(db, roleManager, changedUsers, ct);
        int settingsHolders = await SplitSettingsUpdateAsync(db, timeProvider.GetUtcNow(), changedRoles, changedUsers, ct);
        await db.SaveChangesAsync(ct);

        changedUsers.UnionWith(await db.UserRoles.Where(ur => changedRoles.Contains(ur.RoleId)).Select(ur => ur.UserId).ToListAsync(ct));
        await NewStampsAsync(db, changedUsers, ct);

        string summary =
            $"RR: {reset} default roles set to RoleCatalog; {moved} InventoryManager holders also got BeneficiariesManager and " +
            $"SponsorshipOfficer; {settingsHolders} other holders of Settings.Update got the module settings. " +
            $"Skipped: {(skipped.Count == 0 ? "none" : string.Join(", ", skipped))}.";
        db.Settings.Add(Setting.Seed(
            Marker, timeProvider.GetUtcNow().ToString("O"), MarkerCategory,
            summary.Length <= MaxDescription ? summary : summary[..MaxDescription]).ValueOrThrow());
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogSummary(logger, summary);
    }

    /// <summary>Creates the four roles; returns the ones whose code name was already taken.</summary>
    private static async Task<List<string>> CreateNewRolesAsync(RoleManager<AppRole> roleManager)
    {
        List<string> taken = [];
        foreach (string name in NewRoles)
        {
            if (await roleManager.RoleExistsAsync(name))
            {
                taken.Add(name);
                continue;
            }

            DefaultRole definition = RoleCatalog.Find(name)!;
            IdentityResult created = await roleManager.CreateAsync(
                AppRole.CreateCustom(name, definition.Description, definition.NameAr).ValueOrThrow());
            if (!created.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Failed to create role '{name}': {string.Join("; ", created.Errors.Select(e => e.Description))}");
            }
        }

        return taken;
    }

    private static async Task<bool> ResetClaimsAsync(HrDbContext db, Guid roleId, IReadOnlyList<string> desired, CancellationToken ct)
    {
        List<IdentityRoleClaim<Guid>> existing = await db.RoleClaims
            .Where(c => c.RoleId == roleId && c.ClaimType == PermissionClaim.Type)
            .ToListAsync(ct);
        List<IdentityRoleClaim<Guid>> extra = [.. existing.Where(c => !desired.Contains(c.ClaimValue!))];
        string[] missing = [.. desired.Except(existing.Select(c => c.ClaimValue!))];

        db.RoleClaims.RemoveRange(extra);
        db.RoleClaims.AddRange(missing.Select(p => RoleClaim(roleId, p)));
        return extra.Count > 0 || missing.Length > 0;
    }

    private static async Task<int> GiveSuccessorsAsync(
        HrDbContext db, RoleManager<AppRole> roleManager, HashSet<Guid> changedUsers, CancellationToken ct)
    {
        AppRole manager = (await roleManager.FindByNameAsync(InventoryRoleNames.InventoryManager))!;
        List<Guid> holders = await db.UserRoles.Where(ur => ur.RoleId == manager.Id).Select(ur => ur.UserId).ToListAsync(ct);
        foreach (string name in Successors)
        {
            Guid successor = (await roleManager.FindByNameAsync(name))!.Id; // created above, so nobody holds it yet
            db.UserRoles.AddRange(holders.Select(id => new IdentityUserRole<Guid> { UserId = id, RoleId = successor }));
        }

        changedUsers.UnionWith(holders);
        return holders.Count;
    }

    /// <summary>After the reset the only default role left with Settings.Update is Admin, which holds the three already, so the
    /// roles found here are the admin's own (and any skipped one).</summary>
    private static async Task<int> SplitSettingsUpdateAsync(
        HrDbContext db, DateTimeOffset now, HashSet<Guid> changedRoles, HashSet<Guid> changedUsers, CancellationToken ct)
    {
        int holders = 0;

        List<Guid> roles = await db.RoleClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && c.ClaimValue == SettingsPermissions.Update)
            .Select(c => c.RoleId).Distinct().ToListAsync(ct);
        foreach (Guid roleId in roles)
        {
            List<string> held = await db.RoleClaims
                .Where(c => c.RoleId == roleId && c.ClaimType == PermissionClaim.Type)
                .Select(c => c.ClaimValue!).ToListAsync(ct);
            string[] missing = [.. ModuleSettings.Except(held)];
            if (missing.Length > 0)
            {
                db.RoleClaims.AddRange(missing.Select(p => RoleClaim(roleId, p)));
                changedRoles.Add(roleId);
                holders++;
            }
        }

        List<Guid> users = await db.UserClaims
            .Where(c => c.ClaimType == PermissionClaim.Type && c.ClaimValue == SettingsPermissions.Update)
            .Select(c => c.UserId).Distinct().ToListAsync(ct);
        db.UserClaims.AddRange(users.SelectMany(id => ModuleSettings.Select(p =>
            new IdentityUserClaim<Guid> { UserId = id, ClaimType = PermissionClaim.Type, ClaimValue = p })));
        changedUsers.UnionWith(users);
        holders += users.Count;

        // A lapsed override grants and denies nothing, so it isn't copied.
        List<UserPermissionOverride> overrides = await db.UserPermissionOverrides
            .Where(o => o.Permission == SettingsPermissions.Update && (o.ExpiresAt == null || o.ExpiresAt > now))
            .ToListAsync(ct);
        foreach (UserPermissionOverride source in overrides)
        {
            db.UserPermissionOverrides.AddRange(ModuleSettings.Select(p => (source.IsGranted
                ? UserPermissionOverride.Grant(source.UserId, p, source.GrantedById, OverrideReason, now, source.ExpiresAt)
                : UserPermissionOverride.Deny(source.UserId, p, source.GrantedById, OverrideReason, now, source.ExpiresAt)).ValueOrThrow()));
            changedUsers.Add(source.UserId);
        }

        return holders + overrides.Count;
    }

    /// <summary>Straight to the column: <c>UserManager</c> would re-validate every employee, and one old row that fails a newer
    /// rule must not stop the start. A null stamp means no access was ever given; it stays null (see SecurityStampBump).</summary>
    private static async Task NewStampsAsync(HrDbContext db, HashSet<Guid> userIds, CancellationToken ct)
    {
#pragma warning disable AMS0002 // seeding: no caller, so no scope
        foreach (Guid id in userIds)
        {
            string stamp = Guid.NewGuid().ToString("N");
            await db.Users.Where(u => u.Id == id && u.SecurityStamp != null)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.SecurityStamp, stamp), ct);
        }
#pragma warning restore AMS0002
    }

    private static IdentityRoleClaim<Guid> RoleClaim(Guid roleId, string permission) =>
        new() { RoleId = roleId, ClaimType = PermissionClaim.Type, ClaimValue = permission };

    [LoggerMessage(Level = LogLevel.Information, Message = "Seed.RolesRedesignV1: {Summary}")]
    private static partial void LogSummary(ILogger logger, string summary);
}
