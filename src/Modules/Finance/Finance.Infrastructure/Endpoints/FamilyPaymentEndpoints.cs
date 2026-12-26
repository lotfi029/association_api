using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Families;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Finance.Infrastructure.Endpoints;

/// <summary>The money one family received, for the finance card of its page. Readable with Finance.Transactions.View OR
/// Beneficiaries.Sponsorships.View - amounts are null without the first (decided in the handler).</summary>
internal sealed class FamilyPaymentEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGet("/api/finance/families/{familyId:guid}/payments", async (
                Guid familyId, HttpContext http, IQueryHandler<GetFamilyPaymentsQuery, FamilyPayments> handler, CancellationToken ct,
                DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
            (await handler.HandleAsync(new GetFamilyPaymentsQuery(familyId, from, to, page, pageSize), ct)).Match(
                payments =>
                {
                    ListResults.WriteTotal(payments.Items, http);
                    return Results.Ok(payments);
                },
                r => r.ToProblem()))
            .WithTags("Finance.Families")
            .RequireAnyPermission(FinancePermissions.Transactions.View, BeneficiariesPermissions.Sponsorships.View);
}
