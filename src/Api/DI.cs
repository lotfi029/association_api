using System.Globalization;
using System.Net;
using System.Text;
using System.Threading.RateLimiting;
using Api.Authentication;
using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Auditing;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Api;

public static class DI
{
    public static IServiceCollection AddApi(this IServiceCollection services, IConfiguration cfg)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();

        // The composition root, not a module - it must see every module's own IPermissionSource
        // registration regardless of load order, and DI resolves the IEnumerable<IPermissionSource>
        // constructor parameter lazily on first use, so registering it here (before the module
        // loop in Program.cs runs) is safe.
        services.AddSingleton<IPermissionRegistry, PermissionRegistry>();

        // Singleton to match AuditSaveChangesInterceptor, which consumes it - see
        // ModuleDbContextRegistration.AddModuleDbContext for why that lifetime is load-bearing.
        // Registration ORDER matters: Program.cs runs AddApi before the module loop, so this wins
        // over the TryAdd'd NullAuditContextAccessor every module registers. Reverse the two and
        // audit silently loses every actor.
        services.AddSingleton<IAuditContextAccessor, HttpAuditContextAccessor>();

        string? jwtKey = cfg["JwtSettings:Key"];
        if (string.IsNullOrWhiteSpace(jwtKey))
        {
            throw new InvalidOperationException(
                "JwtSettings:Key is not configured. Set it with "
                + "`dotnet user-secrets set \"JwtSettings:Key\" \"<a long random value>\" --project src/Api` "
                + "for local development, or via configured environment variables elsewhere. There is no "
                + "default - a committed signing key is a credential in the repository.");
        }

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = cfg["JwtSettings:Issuer"],
                    ValidateAudience = true,
                    ValidAudience = cfg["JwtSettings:Audience"],
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero,
                };

                // SEC-1/A2: per-request revalidation - see TokenSessionRevalidation below for the
                // full reasoning (why one DB read per request is accepted, why 503 vs 401 is
                // split the way it is). Without this, a signature-valid, unexpired token kept
                // working for up to ExpiryMinutes after the employee it names was revoked,
                // deactivated, stripped of roles, or had their password changed - the whole
                // security-stamp-invalidation mechanism (H12) bumped a value nothing on the
                // request path ever read.
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = TokenSessionRevalidation.OnTokenValidatedAsync,
                    OnChallenge = TokenSessionRevalidation.OnChallengeAsync,
                };
            });

        services.AddAuthorization();
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, AnyPermissionAuthorizationHandler>();

        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails();

        // INV-FIX-5/M12: a shared, cross-cutting service (both Hr's contract/employee files and
        // Inventory's own distribution proofs write through it), registered here rather than as a
        // side effect of one specific module's own composition root.
        services.AddFileStorage(cfg);

        services.AddOpenApi(options =>
            options.AddDocumentTransformer<BearerSecuritySchemeTransformer>());

        services.AddCors(corsOptions =>
        {
            string[] allowedOrigins = cfg.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
            // SEC-3: AllowCredentials so a web app on a listed origin can send the refresh cookie.
            corsOptions.AddPolicy(CorsPolicies.Default, policy =>
                // RV6: the optional-paging total is readable by the browser (ListResults.TotalCountHeader).
                policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials().WithExposedHeaders(BuildingBlocks.Web.Results.ListResults.TotalCountHeader, "Content-Disposition", "X-Export-Number", "ETag")); // FC A4: the export file name and number; INV3-W AF-8: a document write's new version
        });

        // RV2 (X-L8): /health stays liveness only; /health/ready also checks the database.
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);

        // Arabic first, English second (CLAUDE.md's Arabic-first rule; FR v2 §22). Negotiated from
        // Accept-Language; "ar" when the header is absent or names neither supported culture. The
        // culture this sets is what BuildingBlocks.Web.Localization.ErrorMessages reads via
        // CultureInfo.CurrentUICulture in ResultHttpExtensions.ToProblem.
        services.Configure<RequestLocalizationOptions>(options =>
        {
            CultureInfo[] supportedCultures = [new CultureInfo("ar"), new CultureInfo("en")];
            options.DefaultRequestCulture = new RequestCulture("ar");
            options.SupportedCultures = supportedCultures;
            options.SupportedUICultures = supportedCultures;
            options.ApplyCurrentCultureToResponseHeaders = true;
        });

        // RV2 (X-M4 / HR-L9): three policies instead of H3's one shared bucket (see RateLimitPolicies).
        // Fixed-window, keyed on the client IP - Connection.RemoteIpAddress, which UseForwardedHeaders
        // rewrites only for a request that came through a trusted proxy (below). QueueLimit 0 - a caller
        // over the limit is rejected immediately (429), never made to wait. No limit is lower than
        // before: login keeps H3's 10/min; refresh and the account routes get more.
        services.AddRateLimiter(options =>
        {
            AddIpPolicy(options, RateLimitPolicies.HrLogin, permitsPerMinute: 10);
            AddIpPolicy(options, RateLimitPolicies.HrRefresh, permitsPerMinute: 60);
            AddIpPolicy(options, RateLimitPolicies.HrAccount, permitsPerMinute: 20);
            AddIpPolicy(options, RateLimitPolicies.SignInPanel, permitsPerMinute: 120);
            AddIpPolicy(options, RateLimitPolicies.FamilyExport, permitsPerMinute: 20);
            AddIpPolicy(options, RateLimitPolicies.ExcelExport, permitsPerMinute: 30);
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        });

        // RV2 (X-M4): behind a reverse proxy every client has the proxy's IP. X-Forwarded-For/-Proto are
        // honoured ONLY from a trusted proxy: the framework default (loopback) plus whatever
        // ForwardedHeaders:KnownProxies (IPs) / ForwardedHeaders:KnownNetworks (CIDR) list - never from
        // anyone else, so a client can't pick its own rate-limit bucket by sending the header.
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            foreach (string proxy in cfg.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
            {
                options.KnownProxies.Add(IPAddress.Parse(proxy));
            }

            foreach (string network in cfg.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [])
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
        });

        // Every module's outbox writes land in shared.outbox_messages (each module maps that table
        // on its own DbContext via ConfigureOutbox(ownsMigration: false)) - this is what actually
        // polls and publishes them.
        // FIX-2 (Part E): same fail-fast shape as JwtSettings:Key below and
        // ModuleDbContextRegistration's identical guard - ConnectionStrings:DefaultConnection is no
        // longer committed in appsettings.json.
        string sharedConnectionString = cfg.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException(
                "ConnectionStrings:DefaultConnection is not configured. Set it with "
                + "`dotnet user-secrets set \"ConnectionStrings:DefaultConnection\" "
                + "\"Host=localhost;Port=5544;Database=ams_modular;Username=postgres;Password=<your local password>\" "
                + "--project src/Api`.");
        services.AddDbContext<SharedDbContext>(options => options.UseNpgsql(sharedConnectionString));
        services.AddOutbox();

        return services;
    }

    private static void AddIpPolicy(RateLimiterOptions options, string policy, int permitsPerMinute) =>
        options.AddPolicy(policy, httpContext =>
            RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
}
