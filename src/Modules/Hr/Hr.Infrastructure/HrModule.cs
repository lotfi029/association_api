using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Discovery;
using BuildingBlocks.Documents;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Hr.Contracts;
using Hr.Domain.Identity;
using Hr.Infrastructure.Access;
using Hr.Infrastructure.Authentication;
using Hr.Infrastructure.Organization;
using Hr.Infrastructure.Seeding;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notifications.Contracts.Receivers;
using Notifications.Contracts.Waiting;

namespace Hr.Infrastructure;

/// <summary>
/// The module's composition root. Owns both HR and Identity (Association's D4) - one
/// registration, one schema, one <see cref="HrDbContext"/>.
/// </summary>
internal sealed class HrModule : IModule
{
    public string Name => "Hr";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<HrDbContext>(cfg);

        services
            .AddIdentityCore<Employee>(options =>
            {
                // FR-ACT-007's defaults. Captured once at startup, same simplification the
                // password options below accept - a live-configurable lockout policy would need
                // a custom lockout mechanism bypassing Identity's own, which H3 does not build.
                // Password options stay PERMISSIVE deliberately: ChangePasswordHandler validates
                // the new password against live Setting rows itself (FR-ACT-005's "configurable
                // by Admin" requirement), so Identity's own static validators must not ALSO
                // reject a password that this module's live policy already accepted.
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(30);
                options.Password.RequiredLength = 1;
                options.Password.RequireUppercase = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireDigit = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredUniqueChars = 0;
                options.User.RequireUniqueEmail = false;
            })
            .AddRoles<AppRole>()
            .AddEntityFrameworkStores<HrDbContext>()
            .AddDefaultTokenProviders();

        services
            .AddOptions<JwtOptions>()
            .Bind(cfg.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // SEC-3: the cookie session (one work day, idle limit, sign-in throttle per IP).
        services
            .AddOptions<AuthSessionOptions>()
            .Bind(cfg.GetSection(AuthSessionOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // INV-FIX-5/M12: IFileStorage/FileStorageOptions registration moved to
        // BuildingBlocks.Web.Files.FileStorageServiceCollectionExtensions.AddFileStorage, called
        // once from Api/DI.cs - a shared, cross-cutting service has no business being registered
        // as a side effect of this one module's own composition root.

        services.AddSingleton<IPermissionSource, HrPermissionSource>();
        services.AddScoped<IEffectivePermissionService, EffectivePermissionService>();
        services.AddScoped<IJwtProvider, JwtProvider>();

        // SEC-1/A2: resolved by Api/DI.cs's OnTokenValidated hook from
        // context.HttpContext.RequestServices on every authenticated request.
        services.AddScoped<ITokenSessionValidator, TokenSessionValidator>();

        // H8: the manager-scope seam. No decorator - see PROGRESS.md's H8 entry and CLAUDE.md's
        // "Business rules" for why the plan's original decorator design was corrected against
        // real source. IEmployeeContext is scoped (per-request), matching ICurrentUser's own
        // lifetime.
        services.AddScoped<IEmployeeContext, EmployeeContext>();

        // LH: the letterhead every export prints - the saved row, cached, else the configured defaults.
        services.AddSingleton<OrganizationBrandingCache>();
        services.AddScoped<IOrganizationBrandingSource, OrganizationBrandingSource>();

        // B1: a read-only, cross-module employee directory - Inventory and Kitchen reference
        // this interface from their own *.Application projects (never from their own *.Contracts,
        // preserving the no-Contracts-references-Contracts invariant).
        services.AddScoped<IEmployeeDirectory, EmployeeDirectory>();
        services.AddScoped<IEmployeeAccessReader, EmployeeAccessReader>(); // association_docs#292: who a notification reaches
        services.AddScoped<IDepartmentReach, DepartmentReach>(); // association_docs#303: inside which departments

        // DA-2 / DA-3 (association_web design v2): HR's part of the global search and the recent activity feed.
        services.AddScoped<IGlobalSearchSource, Discovery.HrSearchSource>();

        services.AddModuleCqrs<HrDbContext>(Assembly.Load("Hr.Application"));
        services.AddWaitingSources(Assembly.Load("Hr.Application")); // association_docs#292: what waits here, for the notifications

        services.AddModuleIntegrationEvents<HrDbContext>(typeof(HrModule).Assembly);

        // FIX-2 (Part E): refresh_tokens grew one row per login/refresh with nothing ever deleted -
        // see the service's own doc comment for why only past-ExpiresAt rows are pruned.
        services.AddHostedService<RefreshTokenPruningService>();
        services.AddHostedService<OverrideExpiryJob>(); // FIX-I2

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(HrModule).Assembly);

    /// <summary>
    /// Order matters and mirrors Association's own `MigrationRunner` sequence: lookups before the
    /// admin user (its Department FK is non-nullable), roles before role
    /// claims (need the role rows to attach claims to) and before the admin user (needs the Admin
    /// role to assign). Settings has no dependency on anything else here.
    /// <para>
    /// <b>INV-FIX-1/B2/D4:</b> <see cref="Seeding.InventoryRoleSeeder"/> runs right after
    /// <see cref="RoleClaimSeeder"/> - it needs <see cref="HrDbContext.Settings"/> to exist (it
    /// does, from H6) and reads/writes the SAME marker table <see cref="SettingsSeeder"/> seeds
    /// into below, with no ordering dependency between the two beyond both needing the schema.
    /// </para>
    /// </summary>
    public async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        HrDbContext db = services.GetRequiredService<HrDbContext>();
        UserManager<Employee> userManager = services.GetRequiredService<UserManager<Employee>>();
        RoleManager<AppRole> roleManager = services.GetRequiredService<RoleManager<AppRole>>();
        IPermissionRegistry registry = services.GetRequiredService<IPermissionRegistry>();
        IConfiguration cfg = services.GetRequiredService<IConfiguration>();
        TimeProvider timeProvider = services.GetRequiredService<TimeProvider>();

        await LookupSeeder.SeedAsync(db, ct);
        await RoleSeeder.SeedAsync(roleManager, ct);
        await RoleClaimSeeder.SeedAsync(db, roleManager, registry, ct);
        await HrRedesignCleanupSeeder.SeedAsync(
            db, timeProvider, services.GetRequiredService<ILoggerFactory>().CreateLogger("Hr.Seeding.HrRedesignCleanup"), ct);
        await SponsorEngineCleanupSeeder.SeedAsync(
            db, timeProvider, services.GetRequiredService<ILoggerFactory>().CreateLogger("Hr.Seeding.SponsorEngineCleanup"), ct);
        await InventoryRoleSeeder.SeedAsync(
            db, roleManager, registry, timeProvider, services.GetRequiredService<ILoggerFactory>().CreateLogger("Hr.Seeding.InventoryRoles"), ct);
        await KitchenRoleSeeder.SeedAsync(
            db, roleManager, registry, timeProvider, services.GetRequiredService<ILoggerFactory>().CreateLogger("Hr.Seeding.KitchenRoles"), ct);
        await FinanceRoleSeeder.SeedAsync(db, roleManager, registry, timeProvider, ct);
        await ApprovalsCleanupSeeder.SeedAsync(
            db, timeProvider, services.GetRequiredService<ILoggerFactory>().CreateLogger("Hr.Seeding.ApprovalsCleanup"), ct);
        await AssetsPayrollCleanupSeeder.SeedAsync(
            db, timeProvider, services.GetRequiredService<ILoggerFactory>().CreateLogger("Hr.Seeding.AssetsPayrollCleanup"), ct);
        await EntriesPartiesCleanupSeeder.SeedAsync(
            db, timeProvider, services.GetRequiredService<ILoggerFactory>().CreateLogger("Hr.Seeding.EntriesPartiesCleanup"), ct);
        // RR: after every older role step - it sets the default roles to RoleCatalog, whatever those steps left.
        await RolesRedesignSeeder.SeedAsync(
            db, roleManager, registry, timeProvider, services.GetRequiredService<ILoggerFactory>().CreateLogger("Hr.Seeding.RolesRedesign"), ct);
        await AdminSeeder.SeedAsync(
            db, userManager, cfg, registry, timeProvider, services.GetRequiredService<ILoggerFactory>().CreateLogger("Hr.Seeding.Admin"), ct);
        await SettingsSeeder.SeedAsync(db, ct);
    }
}
