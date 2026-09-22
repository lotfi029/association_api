using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.ContributionKinds;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>Plan §2.6: no dedicated permission group for this lookup - gated on
/// <c>Settings.View</c>/<c>Settings.Update</c>, shaped exactly like Hr's own
/// <c>LookupEndpoints.cs</c>.</summary>
internal sealed class ContributionKindEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder kinds = app.MapGroup("/api/inventory/contribution-kinds").WithTags("Inventory.ContributionKinds");

        kinds.MapGet("/", async (
            IQueryHandler<GetContributionKindsQuery, IReadOnlyList<ContributionKindSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<ContributionKindSummary>> result = await handler.HandleAsync(new GetContributionKindsQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.View);

        kinds.MapPost("/", async (
            CreateContributionKindCommand command, ICommandHandler<CreateContributionKindCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/contribution-kinds/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.Update);

        kinds.MapPut("/{id:guid}", async (
            Guid id, UpdateContributionKindRequest request, ICommandHandler<UpdateContributionKindCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateContributionKindCommand(id, request.NameAr, request.NameEn, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.Update);
    }

    private sealed record UpdateContributionKindRequest(string NameAr, string? NameEn, bool IsActive);
}
