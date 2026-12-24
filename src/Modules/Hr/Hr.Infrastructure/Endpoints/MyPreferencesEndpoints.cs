using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Hr.Contracts.Preferences;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Hr.Infrastructure.Endpoints;

/// <summary>OP-71: <c>GET /api/employees/me/preferences</c> and <c>PUT /api/employees/me/preferences/{key}</c> - the caller's
/// own pins, any signed-in employee, no permission. The employee is always the token's: nothing in the request names one.</summary>
internal sealed class MyPreferencesEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/employees/me/preferences").WithTags("Employees");

        group.MapGet("/", async (IQueryHandler<GetMyPreferencesQuery, MyPreferences> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetMyPreferencesQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAuthorization();

        group.MapPut("/{key}", async (
            string key, ReplacePreferenceRequest request, ICommandHandler<ReplaceMyPreferenceCommand, MyPreferences> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReplaceMyPreferenceCommand(key, request.Ids), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAuthorization();
    }

    private sealed record ReplacePreferenceRequest(IReadOnlyList<string?>? Ids);
}
