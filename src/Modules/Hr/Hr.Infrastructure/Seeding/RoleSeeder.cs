using Hr.Contracts;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// The 4 system roles (FR-ROL-001). <see cref="RoleManager{TRole}.CreateAsync"/> is itself
/// idempotency-safe to call repeatedly only if guarded by an existence check first (it would
/// otherwise violate the unique index on <c>NormalizedName</c> and return a failed
/// <see cref="IdentityResult"/>, not throw) - checked explicitly here rather than relying on that.
/// <para>
/// <b>Correction, INV-FIX-1/B2/D4:</b> N9 also seeded the two non-system Inventory starting-point
/// roles here, with this class's own doc comment claiming "this seeder never re-creates one it
/// finds missing" - false: the existence check ran on every boot, so deleting either role
/// resurrected it on the next restart, and <c>RoleClaimSeeder</c>'s own additive re-assert did the
/// same to a revoked claim. Moved to <see cref="InventoryRoleSeeder"/>, which seeds both roles and
/// their claims exactly once (a persistent marker, not a per-boot existence check) - see that
/// class's own doc comment. This class's system-role behavior is genuinely unchanged: a system
/// role's own re-assert-on-every-boot IS the intended, documented behavior for those four, not a
/// bug being fixed here.
/// </para>
/// </summary>
internal static class RoleSeeder
{
    public static async Task SeedAsync(RoleManager<AppRole> roleManager, CancellationToken ct)
    {
        (string Name, string NameAr, string Description)[] systemRoles =
        [
            (SystemRoleNames.Admin, "مدير النظام", "كل الصلاحيات"),
            (SystemRoleNames.HR, "الموارد البشرية", "إدارة شؤون الموظفين"),
            (SystemRoleNames.Manager, "مدير إدارة", "صلاحيات على موظفي إدارته"),
            (SystemRoleNames.Employee, "موظف", "الخدمة الذاتية"),
        ];

        foreach ((string name, string nameAr, string description) in systemRoles)
        {
            if (!await roleManager.RoleExistsAsync(name))
            {
                await roleManager.CreateAsync(AppRole.CreateSystem(name, description, nameAr));
            }
        }

        ct.ThrowIfCancellationRequested();
    }
}
