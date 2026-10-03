using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildingBlocks.Web.Files;

/// <summary>
/// INV-FIX-5/M12. <see cref="IFileStorage"/> was promoted to <c>BuildingBlocks.Web</c> at N0.3 so a
/// second module could share it without a second implementation - but its DI REGISTRATION stayed
/// behind in <c>Hr.Infrastructure/HrModule.cs</c>, a genuine module-ordering hazard: a shared,
/// cross-cutting service registered as a side effect of one specific module's own composition root
/// rather than by the application itself. Moved here, called once from <c>Api/DI.cs</c>'s own
/// <c>AddApi</c>, independent of which modules are registered or in what order.
/// </summary>
public static class FileStorageServiceCollectionExtensions
{
    public static IServiceCollection AddFileStorage(this IServiceCollection services, IConfiguration cfg)
    {
        services
            .AddOptions<FileStorageOptions>()
            .Bind(cfg.GetSection(FileStorageOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddScoped<IFileStorage, FileStorage>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddHostedService<TempFileSweeper>(); // RV2 (X-L3)

        // The outer, hard multipart cap (Kestrel/the form reader itself refuses an oversized body
        // before any handler code runs) - each upload endpoint's own BoundedStreamReader chunked
        // copy is the inner guard beneath this, never relying on this alone.
        services.Configure<FormOptions>(
            o => o.MultipartBodyLengthLimit = cfg.GetValue("FileStorage:MaxUploadBytes", 10L * 1024 * 1024));

        return services;
    }
}
