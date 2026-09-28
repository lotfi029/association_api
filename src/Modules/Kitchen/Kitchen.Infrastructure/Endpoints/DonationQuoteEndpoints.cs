using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Contracts.Production;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>MC-A2 (§4.3, §5): the donation-quote service and the costing dashboard. Convert needs BOTH
/// <c>Kitchen.DonationQuotes.Manage</c> and <c>Kitchen.Production.Create</c> (two permission requirements, both enforced).</summary>
internal sealed class DonationQuoteEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder quotes = app.MapGroup("/api/kitchen/donation-quotes").WithTags("Kitchen.DonationQuotes");

        quotes.MapGet("/", async (
            IQueryHandler<GetDonationQuotesQuery, IReadOnlyList<QuoteSummary>> handler, CancellationToken ct, string? status = null, Guid? kitchenId = null) =>
        {
            Result<IReadOnlyList<QuoteSummary>> result = await handler.HandleAsync(new GetDonationQuotesQuery(status, kitchenId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.DonationQuotes.View);

        quotes.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetDonationQuoteQuery, QuoteDetail> handler, CancellationToken ct) =>
        {
            Result<QuoteDetail> result = await handler.HandleAsync(new GetDonationQuoteQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.DonationQuotes.View);

        quotes.MapGet("/{id:guid}/print", async (Guid id, IQueryHandler<GetDonationQuotePrintQuery, QuotePrint> handler, CancellationToken ct) =>
        {
            Result<QuotePrint> result = await handler.HandleAsync(new GetDonationQuotePrintQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.DonationQuotes.View);

        quotes.MapPost("/", async (CreateDonationQuoteCommand command, ICommandHandler<CreateDonationQuoteCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/kitchen/donation-quotes/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.DonationQuotes.Manage);

        quotes.MapPut("/{id:guid}", async (Guid id, QuoteRequest request, ICommandHandler<UpdateDonationQuoteCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateDonationQuoteCommand(
                id, request.MealId, request.Servings, request.Mode, request.ValidUntil, request.KitchenId, request.SeasonId, request.DonorSupplierId,
                request.DonorNameAr, request.DonorPhone, request.Notes, request.DonorProvidesProductIds), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.DonationQuotes.Manage);

        quotes.MapPost("/{id:guid}/send", async (Guid id, ICommandHandler<SendDonationQuoteCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SendDonationQuoteCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.DonationQuotes.Manage);

        quotes.MapPost("/{id:guid}/accept", async (
            Guid id, AcceptRequest request, ICommandHandler<AcceptDonationQuoteCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new AcceptDonationQuoteCommand(id, request.AgreedAmount, request.DonorSupplierId, request.CreateDonor, request.KitchenId), ct);
            return result.Match(donorId => Results.Ok(new { donorSupplierId = donorId }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.DonationQuotes.Manage);

        quotes.MapPost("/{id:guid}/decline", async (Guid id, ICommandHandler<DeclineDonationQuoteCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new DeclineDonationQuoteCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.DonationQuotes.Manage);

        quotes.MapPost("/{id:guid}/convert", async (
            Guid id, ConvertRequest request, ICommandHandler<ConvertDonationQuoteCommand, ProductionRequestResult> handler, CancellationToken ct) =>
        {
            Result<ProductionRequestResult> result = await handler.HandleAsync(
                new ConvertDonationQuoteCommand(id, request.KitchenId, request.ProductionDate, request.StoreWarehouseId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.DonationQuotes.Manage).RequirePermission(KitchenPermissions.Production.Create);

        app.MapGet("/api/kitchen/costing/dashboard", async (
            IQueryHandler<GetCostingDashboardQuery, CostingDashboard> handler, CancellationToken ct, Guid? kitchenId = null, Guid? seasonId = null) =>
        {
            Result<CostingDashboard> result = await handler.HandleAsync(new GetCostingDashboardQuery(kitchenId, seasonId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Kitchen.Costing").RequirePermission(KitchenPermissions.Costing.View);
    }

    private sealed record QuoteRequest(
        Guid MealId, int Servings, string Mode, DateOnly ValidUntil, Guid? KitchenId, Guid? SeasonId, Guid? DonorSupplierId, string? DonorNameAr,
        string? DonorPhone, string? Notes, IReadOnlyList<Guid>? DonorProvidesProductIds);

    private sealed record AcceptRequest(decimal? AgreedAmount, Guid? DonorSupplierId, NewDonor? CreateDonor, Guid? KitchenId = null);

    private sealed record ConvertRequest(Guid KitchenId, DateOnly ProductionDate, Guid? StoreWarehouseId);
}
