using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>FR §20: the seven settings under the same borrowed <c>Settings.View</c>/
/// <c>Settings.Update</c> gate every other small Inventory lookup already uses.</summary>
internal sealed class InventorySettingsEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder settings = app.MapGroup("/api/inventory/settings").WithTags("Inventory.Settings");

        settings.MapGet("/", async (
            IQueryHandler<GetInventorySettingsQuery, IReadOnlyList<InventorySettingItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<InventorySettingItem>> result = await handler.HandleAsync(new GetInventorySettingsQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.View);

        settings.MapPut("/{key}", async (
            string key, UpdateSettingRequest request, ICommandHandler<UpdateInventorySettingCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateInventorySettingCommand(key, request.Value), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.Update);
    }

    private sealed record UpdateSettingRequest(string Value);
}
