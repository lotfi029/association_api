using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Beneficiaries.Infrastructure.Endpoints;

/// <summary>B1.2-2: read-only, role-safe reference lookups for the beneficiary-registration
/// screen, gated <c>Inventory.Families.View</c> - deliberately a separate file from
/// <c>BeneficiaryLookupEndpoints.cs</c>, which despite its name is the Social Status/Case Type
/// admin CRUD surface (gated <c>Settings.View</c>/<c>Settings.Update</c>), left untouched here.
/// Reuses the same queries/handlers as that CRUD surface, projecting to a narrower response
/// shape.</summary>
internal sealed class BeneficiaryReferenceLookupEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        foreach (string prefix in new[] { "/api/families" } /* FIX-B1: the /api/beneficiaries alias answers 410 */)
        {
            RouteGroupBuilder lookups = app.MapGroup(prefix + "/lookups").WithTags("Families");

            lookups.MapGet("/social-statuses", async (
                IQueryHandler<GetSocialStatusesQuery, IReadOnlyList<SocialStatusSummary>> handler, CancellationToken ct,
                bool includeInactive = false) =>
            {
                Result<IReadOnlyList<SocialStatusSummary>> result = await handler.HandleAsync(new GetSocialStatusesQuery(includeInactive), ct);
                return result.Match(
                    summaries => Results.Ok(summaries.Select(s => new SocialStatusLookupItem(s.Id, s.NameAr, s.IsActive)).ToList()),
                    r => r.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

            lookups.MapGet("/case-types", async (
                IQueryHandler<GetCaseTypesQuery, IReadOnlyList<CaseTypeSummary>> handler, CancellationToken ct,
                bool includeInactive = false) =>
            {
                Result<IReadOnlyList<CaseTypeSummary>> result = await handler.HandleAsync(new GetCaseTypesQuery(includeInactive), ct);
                return result.Match(
                    summaries => Results.Ok(summaries.Select(c => new CaseTypeLookupItem(c.Id, c.NameAr, c.IsActive)).ToList()),
                    r => r.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

            // BS-A2: the priority picker (role-safe echo of the admin list).
            lookups.MapGet("/priorities", async (
                IQueryHandler<GetPrioritiesQuery, IReadOnlyList<PrioritySummary>> handler, CancellationToken ct,
                bool includeInactive = false) =>
            {
                Result<IReadOnlyList<PrioritySummary>> result = await handler.HandleAsync(new GetPrioritiesQuery(includeInactive), ct);
                return result.Match(
                    items => Results.Ok(items.Select(p => new PriorityLookupItem(p.Id, p.NameAr, p.Rank, p.ColorToken, p.IsActive)).ToList()),
                    r => r.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);
        }
    }
}
