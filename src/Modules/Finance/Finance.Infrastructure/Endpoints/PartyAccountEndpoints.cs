using Beneficiaries.Contracts;
using BuildingBlocks;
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
/// phase 4: moves between one sponsor's pockets, the free pocket's fund, closing an account; phase 5: the reads (list + facets,
/// header, by party, pockets, statement + CSV), readable with Finance.Transactions.View OR Beneficiaries.Sponsorships.View -
/// amounts are null without the first (decided in the handlers, PartyMoneyView).</summary>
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
        string[] read = [FinancePermissions.Transactions.View, BeneficiariesPermissions.Sponsorships.View];

        group.MapGet("/", async (
                HttpContext http, IQueryHandler<GetPartyAccountsQuery, IReadOnlyList<PartyAccountRow>> handler, CancellationToken ct,
                string? type = null, string? search = null, bool? hasWaiting = null, int? page = null, int? pageSize = null) =>
            (await handler.HandleAsync(new GetPartyAccountsQuery(type, search, hasWaiting, page, pageSize), ct))
                .Match(list => ListResults.Ok(list, http), r => r.ToProblem()))
            .RequireAnyPermission(read);

        group.MapGet("/facets", async (
                IQueryHandler<GetPartyAccountFacetsQuery, PartyAccountFacets> handler, CancellationToken ct,
                string? type = null, string? search = null, bool? hasWaiting = null) =>
            (await handler.HandleAsync(new GetPartyAccountFacetsQuery(type, search, hasWaiting), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(read);

        group.MapGet("/by-party", async (
                IQueryHandler<GetPartyAccountByPartyQuery, PartyAccountDetail> handler, CancellationToken ct, string? type = null, Guid? partyId = null) =>
            (await handler.HandleAsync(new GetPartyAccountByPartyQuery(type, partyId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(read);

        group.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetPartyAccountQuery, PartyAccountDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetPartyAccountQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(read);

        group.MapGet("/{id:guid}/pockets", async (
                Guid id, IQueryHandler<GetPartyPocketsQuery, IReadOnlyList<PartyPocketRow>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetPartyPocketsQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(read);

        // The statement answers JSON or CSV (?format=csv needs Finance.Reports.Export, checked before the query - Respond).
        group.MapGet("/{id:guid}/statement", async (
                Guid id, ICurrentUser user, IQueryHandler<GetPartyStatementQuery, PartyStatement> handler, CancellationToken ct,
                DateOnly? from = null, DateOnly? to = null, Guid? fundId = null, Guid? sponsorshipId = null, string? format = null) =>
            await FinanceReportEndpoints.Respond(user, format, _ => handler.HandleAsync(new GetPartyStatementQuery(id, from, to, fundId, sponsorshipId), ct),
                PartyCsv.Statement, r => $"party-statement-{r.Number}-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}.csv"))
            .RequireAnyPermission(read);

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
