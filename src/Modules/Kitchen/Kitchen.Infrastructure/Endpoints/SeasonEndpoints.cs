using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Seasons;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>SE-A1 (N5-N8): seasons under <c>/api/kitchen/seasons</c> (the plan's own path). View reads,
/// Manage creates / edits (Planned) / activates / closes.</summary>
internal sealed class SeasonEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder seasons = app.MapGroup("/api/kitchen/seasons").WithTags("Kitchen.Seasons");

        seasons.MapGet("/", async (
            IQueryHandler<GetSeasonsQuery, IReadOnlyList<SeasonSummary>> handler, CancellationToken ct, Guid? kitchenId = null, string? status = null) =>
        {
            Result<IReadOnlyList<SeasonSummary>> result = await handler.HandleAsync(new GetSeasonsQuery(kitchenId, status), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Seasons.View);

        seasons.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetSeasonQuery, SeasonDetail> handler, CancellationToken ct) =>
        {
            Result<SeasonDetail> result = await handler.HandleAsync(new GetSeasonQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Seasons.View);

        seasons.MapPost("/", async (CreateSeasonCommand command, ICommandHandler<CreateSeasonCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/kitchen/seasons/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Seasons.Manage);

        seasons.MapPut("/{id:guid}", async (Guid id, UpdateSeasonRequest request, ICommandHandler<UpdateSeasonCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateSeasonCommand(id, request.NameAr, request.StartDate, request.EndDate, request.Description), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Seasons.Manage);

        seasons.MapPost("/{id:guid}/activate", async (Guid id, ICommandHandler<ActivateSeasonCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ActivateSeasonCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Seasons.Manage);

        // KV2 (SE-6): cancel a season that produced nothing.
        seasons.MapPost("/{id:guid}/cancel", async (Guid id, CancelSeasonRequest request, ICommandHandler<CancelSeasonCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelSeasonCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Seasons.Manage);

        seasons.MapGet("/{id:guid}/close-check", async (Guid id, IQueryHandler<GetSeasonCloseCheckQuery, SeasonCloseCheck> handler, CancellationToken ct, bool carryOver = false) =>
        {
            Result<SeasonCloseCheck> result = await handler.HandleAsync(new GetSeasonCloseCheckQuery(id, carryOver), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Seasons.View);

        seasons.MapPost("/{id:guid}/close", async (Guid id, CloseSeasonRequest? request, ICommandHandler<CloseSeasonCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CloseSeasonCommand(id, request?.Notes, request?.CarryOverToSeasonId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Seasons.Manage);

        // SE-A3 (N2/E5c): declared season supporters.
        seasons.MapGet("/{id:guid}/sponsors", async (
            Guid id, IQueryHandler<GetSeasonSponsorsQuery, IReadOnlyList<SeasonSponsorItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<SeasonSponsorItem>> result = await handler.HandleAsync(new GetSeasonSponsorsQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Seasons.View);

        seasons.MapPost("/{id:guid}/sponsors", async (
            Guid id, AddSponsorRequest request, ICommandHandler<AddSeasonSponsorCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(
                new AddSeasonSponsorCommand(id, request.SupplierId, request.Role, request.ContributionAr, request.PledgedAmount, request.Notes), ct);
            return result.Match(sponsorId => Results.Created($"/api/kitchen/seasons/{id}/sponsors", new { id = sponsorId }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Seasons.Manage);

        seasons.MapPut("/sponsors/{sponsorId:guid}", async (
            Guid sponsorId, UpdateSponsorRequest request, ICommandHandler<UpdateSeasonSponsorCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateSeasonSponsorCommand(sponsorId, request.ContributionAr, request.PledgedAmount, request.Notes), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Seasons.Manage);

        seasons.MapPut("/sponsors/{sponsorId:guid}/active", async (
            Guid sponsorId, SetActiveRequest request, ICommandHandler<SetSeasonSponsorActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetSeasonSponsorActiveCommand(sponsorId, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Seasons.Manage);
    }

    private sealed record UpdateSeasonRequest(string NameAr, DateOnly StartDate, DateOnly EndDate, string? Description = null);

    private sealed record AddSponsorRequest(Guid SupplierId, string Role, string? ContributionAr, decimal? PledgedAmount, string? Notes);

    private sealed record UpdateSponsorRequest(string? ContributionAr, decimal? PledgedAmount, string? Notes);

    private sealed record SetActiveRequest(bool IsActive);

    private sealed record CloseSeasonRequest(string? Notes, Guid? CarryOverToSeasonId);
}
