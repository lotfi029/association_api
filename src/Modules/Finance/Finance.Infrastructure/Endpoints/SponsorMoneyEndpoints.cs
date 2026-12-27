using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Sponsors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Finance.Infrastructure.Endpoints;

/// <summary>What one sponsor paid in, for the finance card of their page. Readable with Finance.Transactions.View OR
/// Beneficiaries.Sponsorships.View - amounts are null without the first (decided in the handler).</summary>
internal sealed class SponsorMoneyEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGet("/api/finance/sponsors/{supplierId:guid}/money", async (
                Guid supplierId, IQueryHandler<GetSponsorMoneyQuery, SponsorMoney> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetSponsorMoneyQuery(supplierId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .WithTags("Finance.Sponsors")
            .RequireAnyPermission(FinancePermissions.Transactions.View, BeneficiariesPermissions.Sponsorships.View);
}
