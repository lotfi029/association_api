using System.Reflection;
using Api;
using Api.Discovery;
using Api.Exports;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Localization;
using Scalar.AspNetCore;
using Serilog;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// writeToProviders: true is not decoration. By default UseSerilog REPLACES the whole
// ILoggerProvider set, so any provider registered through ConfigureLogging is silently dropped.
// Nothing in this project relies on that today, but dms-modular's own history (N1-08) is that its
// absence made several schema-isolation assertions pass vacuously - "no captured SQL touches
// schema X" is trivially true when nothing is captured. Costs nothing here; keep it.
builder.Host.UseSerilog(
    (context, loggerConfig) => loggerConfig.ReadFrom.Configuration(context.Configuration),
    writeToProviders: true);

builder.Services.AddApi(builder.Configuration);

// Loaded by assembly NAME, not by referencing any type from it - every IModule implementation is
// internal (only *.Contracts is public), so Api can never name one directly even though it
// references the project - adding-a-module.md's "Discovery, everywhere, is by assembly name"
// convention.
Assembly[] moduleAssemblies =
[
    Assembly.Load("Hr.Infrastructure"),
    Assembly.Load("Inventory.Infrastructure"),
    Assembly.Load("Suppliers.Infrastructure"),
    Assembly.Load("Beneficiaries.Infrastructure"),
    Assembly.Load("Kitchen.Infrastructure"),
    Assembly.Load("Finance.Infrastructure"),
    Assembly.Load("Notifications.Infrastructure"),
];
IReadOnlyList<IModule> modules = ModuleDiscovery.DiscoverModules(moduleAssemblies);

foreach (IModule module in modules)
{
    module.Register(builder.Services, builder.Configuration);
}

WebApplication app = builder.Build();

if (app.Environment.IsDevelopment())
{
    // The API docs carry the association's logo (رواد) as their favicon: wwwroot holds favicon.ico / favicon.png, the
    // same files as the web client's (association_web public/), served only here, alongside the docs themselves.
    app.UseStaticFiles();
    app.MapOpenApi();
    app.MapScalarApiReference(options => options.WithFavicon("/favicon.png"));
}

// RV2 (X-M4): first, so the rate limiter and logging see the real client IP - but only for a request
// from a trusted proxy (ForwardedHeadersOptions in DI.cs).
app.UseForwardedHeaders();
app.UseExceptionHandler();

// SEC-3: no API answer may be kept by a browser or proxy cache (tokens, personal data, files).
app.Use((context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.OnStarting(() =>
        {
            // A route that chose its own policy (the exports set theirs with Pragma) keeps it.
            if (!context.Response.Headers.ContainsKey(Microsoft.Net.Http.Headers.HeaderNames.CacheControl))
            {
                context.Response.Headers.CacheControl = "no-store";
            }
            return Task.CompletedTask;
        });
    }

    return next(context);
});
app.UseCors(CorsPolicies.Default);
app.UseHttpsRedirection();

RequestLocalizationOptions localizationOptions = app.Services
    .GetRequiredService<Microsoft.Extensions.Options.IOptions<RequestLocalizationOptions>>().Value;
app.UseRequestLocalization(localizationOptions);

// FIX-2 (Part E): UseRateLimiter now runs BEFORE UseAuthentication/UseAuthorization - previously
// an unauthenticated or over-the-limit request still paid for the authentication/authorization
// pipeline before the rate limiter ever got a chance to reject it, defeating the point of rate
// limiting a login-brute-force-prone route in the first place (the limiter's own partition keys
// are IP-based, not identity-based, so it needs no information the auth pipeline would have
// supplied anyway).
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseSerilogRequestLogging();

// EXP-1 design B: ?format=xlsx on any CSV report - rewritten to the CSV route, its answer turned into the styled sheet.
app.UseXlsxExport();

// RV2 (X-L8): liveness (no checks run) and readiness (the database check).
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false })
    .AllowAnonymous(); // RV6 (X-L4): AMS0001 now checks Program.cs too - liveness is public on purpose
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") })
    .AllowAnonymous(); // readiness too (a load balancer probes it unauthenticated)

// A minimal authenticated "who am I" endpoint - generically useful on its own, and gives a real
// protected route to assert 401-unauthenticated against before any module exists.
app.MapGet("/api/me", (BuildingBlocks.ICurrentUser currentUser) => Results.Ok(new { currentUser.UserId }))
    .RequireAuthorization();

// EXP-1: a CSV the web built itself (a client-side table) as the same styled Excel file.
app.MapXlsxExport();

// association_docs#260: the report on screen as a PDF, for a phone whose browser cannot print.
app.MapPdfExport();

foreach (IModule module in modules)
{
    module.MapEndpoints(app);
}

// DA-2 / DA-3 (association_web design v2): the global search and the recent activity feed — the two reads that span
// modules, each module contributing through its own permission- and scope-checked source.
app.MapDiscoveryEndpoints();

// Idempotent by contract (see IModule.SeedAsync) - safe to run on every startup, not just the
// first.
using (IServiceScope seedScope = app.Services.CreateScope())
{
    foreach (IModule module in modules)
    {
        await module.SeedAsync(seedScope.ServiceProvider);
    }
}

app.Run();
