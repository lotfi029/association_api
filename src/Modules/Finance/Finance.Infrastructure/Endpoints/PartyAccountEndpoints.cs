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

/// <summary>PTY party accounts. Phase 3: a sponsorship pocket's spending cap (decision 13).</summary>
internal sealed class PartyAccountEndpoints : IEndpoint
{
    public sealed record PocketLimitRequest(Guid FundId, Guid SponsorshipId, decimal? SpendLimit);

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/finance/party-accounts").WithTags("Finance.PartyAccounts");

        group.MapPut("/{id:guid}/pockets/limit", async (
                Guid id, PocketLimitRequest request, ICommandHandler<SetPocketLimitCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetPocketLimitCommand(id, request.FundId, request.SponsorshipId, request.SpendLimit), ct))
                .Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.PartyAccounts.Move);
    }
}
