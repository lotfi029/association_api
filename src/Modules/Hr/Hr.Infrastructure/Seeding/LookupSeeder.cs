using Hr.Domain;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure.Seeding;

/// <summary>
/// Default Departments/JobTitles/ContractTypes - ported from Association's own
/// `LookupSeeder.cs`, trimmed of `WorkSchedules` (out of scope - schedules/attendance were cut in
/// B1/H1) and of every row only Inventory needs. LEAVE-2 removed the `LeaveTypes` block this
/// seeder used to carry - the rebuilt leave domain has no admin-configurable leave-type lookup;
/// its three fixed policy values live in `Setting` rows instead (see `SettingsSeeder`'s own
/// `Leave` category). Runs first in <see cref="Hr.Infrastructure.HrModule.SeedAsync"/>
/// - <see cref="AdminSeeder"/> needs a real Department/JobTitle/ContractType row to exist first
/// (Employee's FKs to all three are non-nullable), matching Association's own seeder ordering.
/// <para>
/// Idempotency: each row is checked for existence by its own <c>NameAr</c> before inserting - the
/// same "row-level <c>WHERE NOT EXISTS</c>" pattern Association's raw-SQL seeders use, expressed
/// as EF queries since this port has no separate one-time migrator tool to run raw SQL from
/// (<c>IModule.SeedAsync</c> runs on every host start - see this repo's <c>HrModule.SeedAsync</c>
/// doc and PROGRESS.md's H6 entry for why that is a deliberate adaptation, not an oversight).
/// </para>
/// </summary>
internal static class LookupSeeder
{
    public static async Task SeedAsync(HrDbContext db, CancellationToken ct)
    {
        await SeedDepartmentsAsync(db, ct);
        await SeedJobTitlesAsync(db, ct);
        await SeedContractTypesAsync(db, ct);
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedDepartmentsAsync(HrDbContext db, CancellationToken ct)
    {
        (string Code, string NameAr, string NameEn)[] defaults =
        [
            ("ADM", "الإدارة العامة", "Administration"),
            ("HR", "الموارد البشرية", "Human Resources"),
            ("IT", "تقنية المعلومات", "Information Technology"),
        ];

        foreach ((string code, string nameAr, string nameEn) in defaults)
        {
            if (!await db.Departments.AnyAsync(d => d.NameAr == nameAr, ct))
            {
                db.Departments.Add(Department.Create(code, nameAr, nameEn));
            }
        }
    }

    private static async Task SeedJobTitlesAsync(HrDbContext db, CancellationToken ct)
    {
        (string NameAr, string NameEn)[] defaults =
        [
            ("مدير النظام", "System Administrator"),
            ("مدير موارد بشرية", "HR Manager"),
            ("أخصائي موارد بشرية", "HR Specialist"),
            ("مدير إدارة", "Department Manager"),
            ("موظف", "Employee"),
        ];

        foreach ((string nameAr, string nameEn) in defaults)
        {
            if (!await db.JobTitles.AnyAsync(j => j.NameAr == nameAr, ct))
            {
                db.JobTitles.Add(JobTitle.Create(nameAr, nameEn));
            }
        }
    }

    private static async Task SeedContractTypesAsync(HrDbContext db, CancellationToken ct)
    {
        (string NameAr, string NameEn)[] defaults =
        [
            ("دوام كامل", "Full Time"),
            ("دوام جزئي", "Part Time"),
            ("عقد مؤقت", "Temporary"),
            ("تدريب", "Internship"),
        ];

        foreach ((string nameAr, string nameEn) in defaults)
        {
            if (!await db.ContractTypes.AnyAsync(c => c.NameAr == nameAr, ct))
            {
                db.ContractTypes.Add(ContractType.Create(nameAr, nameEn));
            }
        }
    }
}
