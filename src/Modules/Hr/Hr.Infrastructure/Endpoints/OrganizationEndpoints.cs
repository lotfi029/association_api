using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.Organization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Hr.Infrastructure.Endpoints;

/// <summary>LH: the official letterhead every export prints - «الإعدادات ← بيانات الجمعية والترويسة». Reading it (and its
/// logo) needs only a signed-in caller: the web's printed pages draw the same letterhead for every role. Changing it is
/// Settings.Update. OP-80: the sign-in panel's text is saved on its own, and <c>/sign-in</c> is the one public read here.</summary>
internal sealed class OrganizationEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder org = app.MapGroup("/api/organization").WithTags("Organization");

        org.MapGet("/letterhead", async (IQueryHandler<GetOrganizationLetterheadQuery, OrganizationLetterhead> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetOrganizationLetterheadQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAuthorization();

        org.MapPut("/letterhead", async (
            UpdateOrganizationLetterheadCommand command, ICommandHandler<UpdateOrganizationLetterheadCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(SettingsPermissions.Update);

        org.MapPut("/sign-in-text", async (
            UpdateOrganizationSignInTextCommand command, ICommandHandler<UpdateOrganizationSignInTextCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(SettingsPermissions.Update);

        // Anonymous on purpose: the sign-in page shows it before anyone signs in.
        org.MapGet("/sign-in", async (IQueryHandler<GetOrganizationSignInQuery, OrganizationSignIn> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetOrganizationSignInQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .AllowAnonymous().RequireRateLimiting(RateLimitPolicies.SignInPanel);

        org.MapGet("/letterhead/logo", async (IQueryHandler<GetOrganizationLogoQuery, OrganizationLogoFile> handler, HttpContext http, CancellationToken ct) =>
        {
            Result<OrganizationLogoFile> result = await handler.HandleAsync(new GetOrganizationLogoQuery(), ct);
            http.Response.Headers.CacheControl = "no-cache";
            return result.Match(f => Results.File(f.Content, f.ContentType, f.FileName), r => r.ToProblem());
        }).RequireAuthorization();

        org.MapPut("/letterhead/logo", async (IFormFile file, ICommandHandler<UploadOrganizationLogoCommand, Guid> handler, CancellationToken ct) =>
        {
            // null = over 1 MB; the handler answers Organization.LogoInvalid.
            byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), 1024 * 1024, ct);
            return (await handler.HandleAsync(new UploadOrganizationLogoCommand(content, file.FileName), ct))
                .Match(id => Results.Ok(new { id }), r => r.ToProblem());
        }).RequirePermission(SettingsPermissions.Update).DisableAntiforgery();

        org.MapDelete("/letterhead/logo", async (ICommandHandler<ResetOrganizationLogoCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ResetOrganizationLogoCommand(), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(SettingsPermissions.Update);
    }
}
