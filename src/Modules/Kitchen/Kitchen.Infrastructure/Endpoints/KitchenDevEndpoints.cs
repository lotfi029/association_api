using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Dev;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KV2: Development-only routes the kv2 proofs drive (Admin: <c>Kitchen.Kitchens.OperateAll</c>). Not mapped in any
/// other environment - a Production host answers 404 (proved in K5).</summary>
internal sealed class KitchenDevEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        if (!app.ServiceProvider.GetRequiredService<IHostEnvironment>().IsDevelopment())
        {
            return;
        }

        RouteGroupBuilder dev = app.MapGroup("/api/kitchen/dev").WithTags("Kitchen.Dev").ExcludeFromDescription();

        dev.MapPost("/stock", async (KitchenDevStockCommand command, ICommandHandler<KitchenDevStockCommand, KitchenDevStockResult> handler, CancellationToken ct) =>
        {
            Result<KitchenDevStockResult> result = await handler.HandleAsync(command, ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.OperateAll);
    }
}
