using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using Hr.Domain;
using Hr.Domain.Files;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure;

/// <summary>
/// Owns schema <c>hr</c>. Identity lives here too (Association's D4) - stock <c>AspNet*</c> table
/// names preserved, moving from SQL Server <c>dbo</c> to Postgres <c>hr</c>. Identity keys are
/// <c>Guid</c> throughout, matching Association exactly (verified against its own
/// <c>HrDbContext.cs</c>): stock <c>IdentityUserClaim&lt;Guid&gt;</c>,
/// <c>IdentityUserRole&lt;Guid&gt;</c>, <c>IdentityUserLogin&lt;Guid&gt;</c>,
/// <c>IdentityRoleClaim&lt;Guid&gt;</c>, <c>IdentityUserToken&lt;Guid&gt;</c> - no
/// <c>AppRoleClaim</c> (H1's correction to the plan's original guess).
/// <para>
/// Named <c>HrDbContext</c>, not <c>HrModuleDbContext</c> - <c>adding-a-module.md</c>'s own rule:
/// the plain name unless the module has its own base-type collision to avoid, and this module
/// does not (its collision is with <c>IdentityDbContext</c>'s own generic parameters, handled by
/// the type arguments themselves, not by renaming the class).
/// </para>
/// </summary>
internal sealed class HrDbContext(DbContextOptions<HrDbContext> options)
    : IdentityDbContext<Employee, AppRole, Guid, IdentityUserClaim<Guid>, IdentityUserRole<Guid>,
        IdentityUserLogin<Guid>, IdentityRoleClaim<Guid>, IdentityUserToken<Guid>>(options)
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PasswordHistoryEntry> PasswordHistory => Set<PasswordHistoryEntry>();
    public DbSet<UserPermissionOverride> UserPermissionOverrides => Set<UserPermissionOverride>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<JobTitle> JobTitles => Set<JobTitle>();
    public DbSet<ContractType> ContractTypes => Set<ContractType>();
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<Leave> Leaves => Set<Leave>();
    public DbSet<LeaveDay> LeaveDays => Set<LeaveDay>();
    public DbSet<LeaveBalance> LeaveBalances => Set<LeaveBalance>();
    public DbSet<EmployeeFile> EmployeeFiles => Set<EmployeeFile>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("hr");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(HrDbContext).Assembly);
        modelBuilder.ConfigureOutbox(ownsMigration: false);
        modelBuilder.ConfigureAudit(ownsMigration: false);
    }
}
