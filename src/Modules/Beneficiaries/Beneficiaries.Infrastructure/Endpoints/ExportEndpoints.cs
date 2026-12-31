using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Exports;
using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;
using SharedKernel;

namespace Beneficiaries.Infrastructure.Endpoints;

/// <summary>FC A4/A5 (plan §6): <c>GET /api/families/{id}/export?format=&amp;template=&amp;sections=</c>
/// (<c>Inventory.Beneficiaries.Export</c>) and <c>GET /api/families/export/blank-form?format=</c>
/// (<c>Inventory.Beneficiaries.View</c>). The file name is sent twice (RFC 5987 <c>filename*</c> with the Arabic name, plus an
/// ASCII <c>filename</c>); <c>Cache-Control: no-store</c>; the export number in <c>X-Export-Number</c>; rate-limited per
/// IP (<see cref="RateLimitPolicies.FamilyExport"/>).
/// <para>EXP-B: <c>POST …/export { ids, format }</c> is the records chosen in a list, in one file. The PDF is for who reads the list; the
/// sheet asks for the module's Export permission too, before anything is read. POST: the ids may be a hundred.</para></summary>
internal sealed class ExportEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder families = app.MapGroup("/api/families").WithTags("Families");

        families.MapGet("/{id:guid}/export", async (
            Guid id, HttpContext http, ICommandHandler<ExportFamilyFileCommand, ExportedFile> handler, CancellationToken ct,
            string? format = null, string? template = null, string? sections = null) =>
        {
            Result<ExportedFile> result = await handler.HandleAsync(new ExportFamilyFileCommand(id, format, template, sections), ct);
            return result.IsFailure ? result.ToProblem() : File(http, result.Value!);
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Export).RequireRateLimiting(RateLimitPolicies.FamilyExport);

        families.MapGet("/export/blank-form", async (
            HttpContext http, ICommandHandler<ExportFamilyFileCommand, ExportedFile> handler, CancellationToken ct, string? format = null) =>
        {
            Result<ExportedFile> result = await handler.HandleAsync(new ExportFamilyFileCommand(null, format, "form", null), ct);
            return result.IsFailure ? result.ToProblem() : File(http, result.Value!);
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View).RequireRateLimiting(RateLimitPolicies.FamilyExport);

        families.MapPost("/export", async (ExportRequest body, ICommandHandler<ExportFamiliesCommand, ExportFile> handler, HttpContext http, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportFamiliesCommand(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(BeneficiariesPermissions.Beneficiaries.Export).RequireRateLimiting(RateLimitPolicies.FamilyExport);

        app.MapPost("/api/needs/export", async (ExportRequest body, IQueryHandler<ExportNeedsQuery, ExportFile> handler, HttpContext http, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportNeedsQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .WithTags("Families").RequireRateLimiting(RateLimitPolicies.ExcelExport)
            .RequireAnyPermission(BeneficiariesPermissions.Beneficiaries.View, BeneficiariesPermissions.Needs.ViewMoney);

        RouteGroupBuilder spn = app.MapGroup("/api/spn").WithTags("Sponsorships").RequireRateLimiting(RateLimitPolicies.ExcelExport);

        spn.MapPost("/sponsorships/export", async (ExportRequest body, IQueryHandler<ExportSpnSponsorshipsQuery, ExportFile> handler, HttpContext http, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportSpnSponsorshipsQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(BeneficiariesPermissions.Sponsorships.View);

        spn.MapPost("/orders/export", async (ExportRequest body, IQueryHandler<ExportSpnOrdersQuery, ExportFile> handler, HttpContext http, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportSpnOrdersQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(BeneficiariesPermissions.Sponsorships.View);

        spn.MapPost("/payments/export", async (ExportRequest body, IQueryHandler<ExportSpnPaymentsQuery, ExportFile> handler, HttpContext http, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportSpnPaymentsQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(BeneficiariesPermissions.Sponsorships.View);

        spn.MapPost("/needs/export", async (ExportRequest body, IQueryHandler<ExportSpnNeedsQuery, ExportFile> handler, HttpContext http, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportSpnNeedsQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(BeneficiariesPermissions.Sponsorships.View);
    }

    private static IResult File(HttpContext http, ExportedFile file)
    {
        var disposition = new ContentDispositionHeaderValue("attachment");
        disposition.SetHttpFileName(file.FileName);
        http.Response.Headers.ContentDisposition = disposition.ToString();
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.Pragma = "no-cache";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        http.Response.Headers["X-Export-Number"] = file.ExportNumber;
        return Results.File(file.Content, file.ContentType);
    }
}
