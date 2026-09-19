using Hr.Contracts;
using Hr.Domain;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// The first login this database ever gets. Ported from Association's own `AdminSeeder.cs` with
/// one deliberate, security-motivated divergence - see the password section below - everything
/// else (which lookup rows it depends on, the role assignment, the idempotency shape) matches.
/// Runs after <see cref="LookupSeeder"/> (needs a real Department/JobTitle/ContractType row -
/// <see cref="Employee"/>'s FKs to all three are non-nullable) and after <see cref="RoleSeeder"/>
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

    public static async Task SeedAsync(HrDbContext db, UserManager<Employee> userManager, IConfiguration cfg, CancellationToken ct)
    {
        if (await userManager.Users.AnyAsync(e => e.EmployeeNumber == EmployeeNumber, ct))
        {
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
        JobTitle jobTitle = await db.JobTitles.FirstAsync(j => j.NameAr == "مدير النظام", ct);
        ContractType contractType = await db.ContractTypes.FirstAsync(c => c.NameAr == "دوام كامل", ct);

        var admin = Employee.Create(
            employeeNumber: EmployeeNumber,
            firstNameAr: "مدير",
            lastNameAr: "النظام",
            firstNameEn: "System",
            lastNameEn: "Administrator",
            nationalId: "00000000000000",
            jobTitleId: jobTitle.Id,
            departmentId: department.Id,
            contractTypeId: contractType.Id,
            hireDate: DateOnly.FromDateTime(DateTime.UtcNow),
            notes: null,
            email: "admin@local",
            phoneNumber: null);

        IdentityResult createResult = await userManager.CreateAsync(admin, password);
        if (!createResult.Succeeded)
        {
            string description = string.Join("; ", createResult.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Seeding the admin user failed: {description}");
        }

        admin.GrantAccess(DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);

        await userManager.AddToRoleAsync(admin, SystemRoleNames.Admin);
    }
}
