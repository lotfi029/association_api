using Hr.Contracts;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// The 4 system roles (FR-ROL-001). Association also seeds two non-system Inventory roles
/// (Storekeeper, InventoryManager) - dropped, Inventory is out of scope for this repository
/// entirely, not just this module. <see cref="RoleManager{TRole}.CreateAsync"/> is itself
/// idempotency-safe to call repeatedly only if guarded by an existence check first (it would
/// otherwise violate the unique index on <c>NormalizedName</c> and return a failed
/// <see cref="IdentityResult"/>, not throw) - checked explicitly here rather than relying on that.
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
