using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.Audit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Hr.Infrastructure.Endpoints;

/// <summary>FIX-I3: the read-only audit log - <c>GET /api/audit?actorId&amp;entityName&amp;from&amp;to&amp;page&amp;pageSize</c>
/// (0-based, <c>X-Total-Count</c>) and the entity filter's choices <c>GET /api/audit/entities</c>. Identity.Audit.View.</summary>
internal sealed class AuditEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder audit = app.MapGroup("/api/audit").WithTags("Audit");

        audit.MapGet("/", async (
            HttpContext http, IQueryHandler<GetAuditLogQuery, AuditLogPage> handler, CancellationToken ct,
            Guid? actorId = null, string? entityName = null, DateOnly? from = null, DateOnly? to = null, int page = 0, int pageSize = 50) =>
        {
            SharedKernel.Result<AuditLogPage> result = await handler.HandleAsync(new GetAuditLogQuery(actorId, entityName, from, to, page, pageSize), ct);
            return result.Match(p =>
            {
                http.Response.Headers[ListResults.TotalCountHeader] = p.TotalCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Results.Ok(p.Items);
            }, r => r.ToProblem());
        }).RequirePermission(IdentityPermissions.Audit.View);

        audit.MapGet("/entities", async (IQueryHandler<GetAuditEntitiesQuery, IReadOnlyList<AuditEntityOption>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetAuditEntitiesQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(IdentityPermissions.Audit.View);
    }
}
