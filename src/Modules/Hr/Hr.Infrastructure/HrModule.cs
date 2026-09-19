using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Hr.Contracts;
using Hr.Domain.Access;
using Hr.Domain.Identity;
using Hr.Infrastructure.Access;
using Hr.Infrastructure.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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

        services.AddSingleton<IModulePermissions>(new ModulePermissionsSet(
            "Hr",
            [
                .. typeof(HrPermissions).GetNestedTypes()
                    .Concat(typeof(IdentityPermissions).GetNestedTypes())
                    .Append(typeof(SettingsPermissions))
                    .SelectMany(t => t.GetFields())
                    .Where(f => f.IsLiteral && f.FieldType == typeof(string))
                    .Select(f => (string)f.GetRawConstantValue()!),
            ]));

        services
            .AddOptions<JwtOptions>()
            .Bind(cfg.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IPermissionRegistry, PermissionRegistry>();
        services.AddScoped<IEffectivePermissionService, EffectivePermissionService>();
        services.AddScoped<IJwtProvider, JwtProvider>();

        services.AddModuleCqrs<HrDbContext>(Assembly.Load("Hr.Application"));

        // H8 adds: services.AddEmployeeScopeDecorator(typeof(HrPermissions).Assembly) here,
        // AFTER AddModuleCqrs so it wraps outermost (adding-a-module.md's own ordering rule).

        services.AddModuleIntegrationEvents<HrDbContext>(typeof(HrModule).Assembly);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(HrModule).Assembly);

    public Task SeedAsync(IServiceProvider services, CancellationToken ct = default) =>
        // H6 adds the real seeders (roles, role claims, lookups, settings, admin user). No-op
        // until then - IModule.SeedAsync's own default is exactly this.
        Task.CompletedTask;
}
