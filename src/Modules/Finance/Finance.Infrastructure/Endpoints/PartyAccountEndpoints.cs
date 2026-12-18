using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Parties;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>PTY party accounts. Phase 3: a sponsorship pocket's spending cap (decision 13);
/// phase 4: moves between one sponsor's pockets, the free pocket's fund, closing an account.</summary>
internal sealed class PartyAccountEndpoints : IEndpoint
{
    public sealed record PocketLimitRequest(Guid FundId, Guid SponsorshipId, decimal? SpendLimit);

    public sealed record MoveRequest(
        Guid FromFundId, Guid? FromSponsorshipId, Guid ToFundId, Guid? ToSponsorshipId, decimal Amount, DateOnly? Date,
        Guid? FromAccountId, Guid? ToAccountId);

    public sealed record FreeFundRequest(Guid FundId);

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/finance/party-accounts").WithTags("Finance.PartyAccounts");

        group.MapPut("/{id:guid}/pockets/limit", async (
                Guid id, PocketLimitRequest request, ICommandHandler<SetPocketLimitCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetPocketLimitCommand(id, request.FundId, request.SponsorshipId, request.SpendLimit), ct))
                .Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.PartyAccounts.Move);

        group.MapPost("/{id:guid}/moves", async (
                Guid id, MoveRequest r, ICommandHandler<MovePocketCommand, PocketMoveResult> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new MovePocketCommand(
                id, r.FromFundId, r.FromSponsorshipId, r.ToFundId, r.ToSponsorshipId, r.Amount, r.Date, r.FromAccountId, r.ToAccountId), ct))
                .Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.PartyAccounts.Move);

        group.MapPut("/{id:guid}/free-fund", async (
                Guid id, FreeFundRequest r, ICommandHandler<SetFreeFundCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetFreeFundCommand(id, r.FundId), ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.PartyAccounts.Move);

        group.MapPost("/{id:guid}/close", async (
                Guid id, ICommandHandler<ClosePartyAccountCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ClosePartyAccountCommand(id), ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.PartyAccounts.Move);
    }
}
