using Hr.Contracts;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// The 4 system roles (FR-ROL-001), plus (N9) the two non-system Inventory starting-point roles
/// FR-PER-INV-003 names - Association's own <c>Storekeeper</c>/<c>InventoryManager</c>, previously
/// dropped here as "Inventory is out of scope entirely," now un-dropped now that it isn't.
/// <see cref="RoleManager{TRole}.CreateAsync"/> is itself idempotency-safe to call repeatedly only
/// if guarded by an existence check first (it would otherwise violate the unique index on
/// <c>NormalizedName</c> and return a failed <see cref="IdentityResult"/>, not throw) - checked
/// explicitly here rather than relying on that.
/// <para>
/// <b>Non-system, freely editable</b> (<see cref="AppRole.CreateCustom"/>, not
/// <see cref="AppRole.CreateSystem"/>) - FR-PER-INV-003's own words, "a starting point," and
/// `AppRole`'s own G2 rename/delete guards only apply to system roles, so an admin can rename or
/// even delete either of these two without this seeder fighting them on the next boot (unlike the
/// 4 system roles, this seeder never re-creates one it finds missing - the existence check only
/// prevents a duplicate on first boot, not a resurrection after a deliberate delete).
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

        (string Name, string NameAr, string Description)[] inventoryStartingRoles =
        [
            (InventoryRoleNames.Storekeeper, "أمين المخزن", "استلام وتوزيع ونقل وإرجاع المخزون - بدون تسويات أو بيانات أساسية"),
            (InventoryRoleNames.InventoryManager, "مدير المخزون", "كل صلاحيات المخزون فيما عدا تعيين أمناء المخازن"),
        ];

        foreach ((string name, string nameAr, string description) in inventoryStartingRoles)
        {
            if (!await roleManager.RoleExistsAsync(name))
            {
                await roleManager.CreateAsync(AppRole.CreateCustom(name, description, nameAr));
            }
        }

        ct.ThrowIfCancellationRequested();
    }
}
