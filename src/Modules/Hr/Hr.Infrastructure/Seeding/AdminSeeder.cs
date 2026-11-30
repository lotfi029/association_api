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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// The first login this database ever gets. Ported from Association's own `AdminSeeder.cs` with
/// one deliberate, security-motivated divergence - see the password section below - everything
/// else (which lookup rows it depends on, the role assignment, the idempotency shape) matches.
/// Runs after <see cref="LookupSeeder"/> (needs a real Department row -
/// <see cref="Employee"/>'s department FK is non-nullable) and after <see cref="RoleSeeder"/>
/// (needs the Admin role to exist to assign it).
/// <para>
/// <b>No committed fallback password.</b> Association's own seeder falls back to a hardcoded
/// constant password when its env var is unset, logging a console warning and continuing - a
/// choice its own source comments document as a deliberate, reverted trade-off for a single
/// WPF-installer-per-site deployment model, where a human is at the console reading that warning
/// at provision time. Nothing plays that role for a container that boots unattended, so this port
/// throws instead of falling back the moment a real admin genuinely needs to be created - a
/// missing secret is what B3's `JwtSettings:Key` fail-fast check already does for the same class
/// of "no default is safe" problem, and this follows the identical shape
/// (<c>AMS_SEED_ADMIN_PASSWORD</c>, already reserved for this by B3's own README). The check runs
/// ONLY when no admin exists yet - once seeded, later boots that lack the variable are not
/// penalized for a secret nothing needs anymore.
/// </para>
/// </summary>
internal static class AdminSeeder
{
    private const string EmployeeNumber = "EMP-0001";

    public static async Task SeedAsync(
        HrDbContext db, UserManager<Employee> userManager, IConfiguration cfg, IPermissionRegistry registry, TimeProvider timeProvider,
        ILogger logger, CancellationToken ct)
    {
        Employee? existing = await userManager.Users.FirstOrDefaultAsync(e => e.EmployeeNumber == EmployeeNumber, ct);
        if (existing is not null)
        {
            if (!string.IsNullOrEmpty(cfg["AMS_SEED_ADMIN_PASSWORD"]))
            {
                // SEC-3: the seed password is needed only to create the admin; leaving it in the environment
                // afterwards keeps a live credential where nothing uses it.
                logger.LogWarning("AMS_SEED_ADMIN_PASSWORD is still set although the admin already exists - remove it from the environment.");
            }

            await RepairAsync(db, userManager, existing, registry, timeProvider, logger, ct);
            return;
        }

        string? password = cfg["AMS_SEED_ADMIN_PASSWORD"];
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "AMS_SEED_ADMIN_PASSWORD is not configured, and no admin user exists yet. Set it with "
                + "`dotnet user-secrets set \"AMS_SEED_ADMIN_PASSWORD\" \"<a strong password>\" --project src/Api` "
                + "for local development, or via configured environment variables elsewhere. There is no "
                + "default - a committed bootstrap password is a credential in the repository.");
        }

        Department department = await db.Departments.FirstAsync(d => d.NameAr == "الإدارة العامة", ct);
        DateTimeOffset now = timeProvider.GetUtcNow(); // RV6 (HR-L5): TimeProvider, not DateTime.UtcNow

        // RV6 (HR-L5): one transaction - create, grant and the Admin role commit together or not at all. Before, a failed
        // AddToRoleAsync (its result ignored) left EMP-0001 without the role, and the next boot saw EMP-0001 and returned.
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

        Employee admin = Employee.Create(
            employeeNumber: EmployeeNumber,
            firstNameAr: "مدير",
            lastNameAr: "النظام",
            nationalId: "00000000000000",
            departmentId: department.Id,
            hireDate: OrganizationCalendar.ToLocalDate(now),
            notes: null,
            email: "admin@local",
            phoneNumber: null).ValueOrThrow();

        Throw(await userManager.CreateAsync(admin, password), "Seeding the admin user");
        admin.GrantAccess(now);
        await db.SaveChangesAsync(ct);
        Throw(await userManager.AddToRoleAsync(admin, SystemRoleNames.Admin), "Giving the seeded admin the Admin role");
        await transaction.CommitAsync(ct);
    }

    /// <summary>RV6 (HR-L5, N9): repairs only when nobody can administer the system any more - no active employee holds
    /// Identity.Roles.AssignPermissions (the G1 condition). Then EMP-0001 gets the Admin role back, logged. Otherwise it only
    /// logs: someone deliberately taken out of Admin stays out.</summary>
    private static async Task RepairAsync(
        HrDbContext db, UserManager<Employee> userManager, Employee admin, IPermissionRegistry registry, TimeProvider timeProvider,
        ILogger logger, CancellationToken ct)
    {
        bool held = await AccessRails.WouldRemainHeldWithoutEmployeeAsync(
            db, IdentityPermissions.Roles.AssignPermissions, registry, Guid.Empty, timeProvider, ct);
        if (held)
        {
            return;
        }

        if (await userManager.IsInRoleAsync(admin, SystemRoleNames.Admin))
        {
            logger.LogWarning("No active employee holds {Permission}, and {EmployeeNumber} already has the Admin role (it may be inactive or without access) - nothing repaired.", IdentityPermissions.Roles.AssignPermissions, EmployeeNumber);
            return;
        }

        Throw(await userManager.AddToRoleAsync(admin, SystemRoleNames.Admin), "Repairing the seeded admin's Admin role");
        logger.LogWarning("No active employee held {Permission} - {EmployeeNumber} was given the Admin role back.", IdentityPermissions.Roles.AssignPermissions, EmployeeNumber);
    }

    private static void Throw(IdentityResult result, string what)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"{what} failed: {string.Join("; ", result.Errors.Select(e => e.Description))}");
        }
    }
}
