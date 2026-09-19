using System.Reflection;
using Api;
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
// references the project. Hr.Infrastructure joins this list in H3, once HrModule exists - see
// adding-a-module.md's "Discovery, everywhere, is by assembly name" convention.
Assembly[] moduleAssemblies = [];
IReadOnlyList<IModule> modules = ModuleDiscovery.DiscoverModules(moduleAssemblies);

foreach (IModule module in modules)
{
    module.Register(builder.Services, builder.Configuration);
}

WebApplication app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseExceptionHandler();
app.UseCors(CorsPolicies.Default);
app.UseHttpsRedirection();

RequestLocalizationOptions localizationOptions = app.Services
    .GetRequiredService<Microsoft.Extensions.Options.IOptions<RequestLocalizationOptions>>().Value;
app.UseRequestLocalization(localizationOptions);

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseSerilogRequestLogging();

app.MapHealthChecks("/health");

// A minimal authenticated "who am I" endpoint - generically useful on its own, and gives a real
// protected route to assert 401-unauthenticated against before any module exists.
app.MapGet("/api/me", (BuildingBlocks.ICurrentUser currentUser) => Results.Ok(new { currentUser.UserId }))
    .RequireAuthorization();

foreach (IModule module in modules)
{
    module.MapEndpoints(app);
}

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
