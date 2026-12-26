using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure.Attachments;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Beneficiaries.Infrastructure.Endpoints;

/// <summary>FC A3 (plan §4), rebuilt by NWF (04 "Beneficiaries"): the needs.
/// <list type="bullet">
/// <item>Tree: <c>GET /api/need-categories/tree</c> (Settings.Manage, RR, with inactive), <c>POST /api/need-categories</c>,
/// <c>PUT /{id}</c>, <c>POST /{id}/active</c> (Settings.Manage); the picker <c>GET /api/families/lookups/need-tree</c>
/// (Beneficiaries.View, active only).</item>
/// <item>Needs: <c>GET /api/families/{id}/needs?beneficiaryId&amp;status</c>, <c>GET /api/needs/{id}</c> (View);
/// <c>POST /api/families/{id}/needs</c>, <c>PUT /api/needs/{id}</c>, <c>POST /api/needs/{id}/cancel</c> (Update);
/// <c>DELETE /api/needs/{id}</c> (Needs.Delete, D13); <c>POST /api/families/{id}/expenses/to-needs</c> (Update, D26). The line-era routes answer 410 <c>Need.RouteGone</c>
/// (<see cref="NeedGoneEndpoints"/>).</item>
/// <item>Documents: <c>POST /api/needs/{id}/documents</c> (multipart), <c>DELETE /api/needs/{id}/documents/{docId}</c>
/// (Attachments.Manage) - the attachment pipeline's rules, the file moved/deleted after commit.</item>
/// <item>Dashboard (N4): <c>GET /api/needs</c>, <c>GET /api/needs/facets</c>, <c>GET /api/needs/became-available</c> (View).</item>
/// <item>Waiting list: <c>GET /api/waiting-list?kind=family|beneficiary|need</c>, <c>GET /api/waiting-list/counts</c> (View).</item>
/// </list>
/// Health (F4): sensitive needs exist only with <c>Members.Health</c> - checked in every handler.</summary>
internal sealed class NeedEndpoints : IEndpoint
{
    private const long MaxBytes = 10L * 1024 * 1024;

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder tree = app.MapGroup("/api/need-categories").WithTags("Family settings");
        tree.MapGet("/tree", async (IQueryHandler<GetNeedTreeQuery, IReadOnlyList<NeedCategoryNode>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<NeedCategoryNode>> result = await handler.HandleAsync(new GetNeedTreeQuery(true), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        tree.MapPost("/", async (NeedCategoryRequest request, ICommandHandler<CreateNeedCategoryCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new CreateNeedCategoryCommand(request), ct);
            return result.Match(id => Results.Created($"/api/need-categories/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        tree.MapPut("/{id:guid}", async (Guid id, NeedCategoryRequest request, ICommandHandler<UpdateNeedCategoryCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateNeedCategoryCommand(id, request), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        tree.MapPost("/{id:guid}/active", async (Guid id, NeedCategoryActiveRequest request, ICommandHandler<SetNeedCategoryActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetNeedCategoryActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        RouteGroupBuilder families = app.MapGroup("/api/families").WithTags("Families");
        families.MapGet("/lookups/need-tree", async (IQueryHandler<GetNeedTreeQuery, IReadOnlyList<NeedCategoryNode>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<NeedCategoryNode>> result = await handler.HandleAsync(new GetNeedTreeQuery(false), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapGet("/{id:guid}/needs", async (
            Guid id, IQueryHandler<GetFamilyNeedsQuery, IReadOnlyList<NeedDto>> handler, CancellationToken ct,
            Guid? beneficiaryId = null, string? status = null) =>
        {
            Result<IReadOnlyList<NeedDto>> result = await handler.HandleAsync(new GetFamilyNeedsQuery(id, beneficiaryId, status), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapPost("/{id:guid}/needs", async (
            Guid id, NeedInput request, ICommandHandler<CreateNeedCommand, NeedCreated> handler, CancellationToken ct) =>
        {
            Result<NeedCreated> result = await handler.HandleAsync(new CreateNeedCommand(id, request), ct);
            return result.Match(r => Results.Created($"/api/needs/{r.Id}", r), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        // D26-D28: family expense lines → needs (all or nothing).
        families.MapPost("/{id:guid}/expenses/to-needs", async (
            Guid id, ConvertExpensesToNeedsRequest request, ICommandHandler<ConvertExpensesToNeedsCommand, IReadOnlyList<NeedCreated>> handler,
            CancellationToken ct) =>
        {
            Result<IReadOnlyList<NeedCreated>> result = await handler.HandleAsync(new ConvertExpensesToNeedsCommand(id, request.Lines ?? []), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        RouteGroupBuilder needs = app.MapGroup("/api/needs").WithTags("Families");
        // NWF N4: the dashboard. The list and the facets bind the same filters (NeedBoardFilter) the same way.
        needs.MapGet("/", async (
            [AsParameters] NeedBoardParams f, IQueryHandler<GetNeedsQuery, IReadOnlyList<NeedDto>> handler, HttpContext http, CancellationToken ct,
            int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<NeedDto>> result = await handler.HandleAsync(new GetNeedsQuery(f.ToFilter(), page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequireAnyPermission(BeneficiariesPermissions.Beneficiaries.View, BeneficiariesPermissions.Needs.ViewMoney);

        needs.MapGet("/facets", async ([AsParameters] NeedBoardParams f, IQueryHandler<GetNeedFacetsQuery, NeedFacets> handler, CancellationToken ct) =>
        {
            Result<NeedFacets> result = await handler.HandleAsync(new GetNeedFacetsQuery(f.ToFilter()), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(BeneficiariesPermissions.Beneficiaries.View, BeneficiariesPermissions.Needs.ViewMoney);

        needs.MapGet("/defaults", async (IQueryHandler<GetNeedDefaultsQuery, NeedDefaults> handler, CancellationToken ct) =>
        {
            Result<NeedDefaults> result = await handler.HandleAsync(new GetNeedDefaultsQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        needs.MapGet("/became-available", async (
            IQueryHandler<GetNeedsBecameAvailableQuery, IReadOnlyList<NeedDto>> handler, HttpContext http, CancellationToken ct,
            int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<NeedDto>> result = await handler.HandleAsync(new GetNeedsBecameAvailableQuery(page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        needs.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetNeedQuery, NeedDetailDto> handler, CancellationToken ct) =>
        {
            Result<NeedDetailDto> result = await handler.HandleAsync(new GetNeedQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(BeneficiariesPermissions.Beneficiaries.View, BeneficiariesPermissions.Needs.ViewMoney);

        // association_docs#138: does the fund cover the need's amount? Read like the need itself; it takes no amount from the
        // request, or a caller without the figures could find the balance by trying amounts.
        needs.MapGet("/{id:guid}/fund-check", async (Guid id, IQueryHandler<GetNeedFundCheckQuery, RecordFundCheck?> handler, CancellationToken ct) =>
        {
            Result<RecordFundCheck?> result = await handler.HandleAsync(new GetNeedFundCheckQuery(id), ct);
            return result.Match(check => check is null ? Results.NoContent() : Results.Ok(check), r => r.ToProblem());
        }).RequireAnyPermission(BeneficiariesPermissions.Beneficiaries.View, BeneficiariesPermissions.Needs.ViewMoney);

        needs.MapPut("/{id:guid}", async (Guid id, NeedInput request, ICommandHandler<UpdateNeedCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateNeedCommand(id, request), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        needs.MapPost("/{id:guid}/cancel", async (Guid id, NeedCancelRequest request, ICommandHandler<CancelNeedCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelNeedCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        needs.MapDelete("/{id:guid}", async (
            Guid id, ICommandHandler<DeleteNeedCommand, IReadOnlyList<string>> handler, IFileStorage fileStorage, ILoggerFactory loggers, CancellationToken ct) =>
        {
            Result<IReadOnlyList<string>> result = await handler.HandleAsync(new DeleteNeedCommand(id), ct);
            if (result.IsFailure)
            {
                return result.ToProblem();
            }

            // The need's own documents go with it - their files after the commit, like every attachment delete.
            foreach (string path in result.Value!)
            {
                await AttachmentEndpoints.DeleteFileAsync(fileStorage, loggers.CreateLogger<NeedEndpoints>(), path);
            }

            return Results.NoContent();
        }).RequirePermission(BeneficiariesPermissions.Needs.Delete);

        // The same upload flow as the family attachments (read the form here; 413 above 10 MB; the file is moved into place
        // only after the transaction commits).
        needs.MapPost("/{id:guid}/documents", async (
            Guid id, HttpRequest request, ICommandHandler<UploadNeedDocumentCommand, Guid> handler, AttachmentUploadState uploadState,
            IFileStorage fileStorage, BeneficiariesDbContext db, CancellationToken ct) =>
        {
            IFormCollection form;
            try
            {
                form = await request.ReadFormAsync(ct);
            }
            catch (InvalidDataException)
            {
                return Result.Failure(FamilyErrors.AttachmentTooLarge).ToProblem();
            }

            IFormFile? file = form.Files.GetFile("file");
            if (file is null)
            {
                return Result.Failure(FamilyErrors.AttachmentFileRequired).ToProblem();
            }

            if (!Guid.TryParse(form["documentTypeId"], out Guid typeId))
            {
                return Result.Failure(CaseDataErrors.DocumentTypeNotFound).ToProblem();
            }

            // RVF: a date that does not parse is a 400 - never silently dropped.
            string? rawDate = NullIfBlank(form["documentDate"]);
            DateOnly? date = null;
            if (rawDate is not null)
            {
                if (!DateOnly.TryParse(rawDate, System.Globalization.CultureInfo.InvariantCulture, out DateOnly d))
                {
                    return Result.Failure(CaseDataErrors.DocumentDateInvalid).ToProblem();
                }

                date = d;
            }
            byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), MaxBytes, ct);
            if (content is null)
            {
                return Result.Failure(FamilyErrors.AttachmentTooLarge).ToProblem();
            }

            Result<Guid> result;
            try
            {
                result = await handler.HandleAsync(new UploadNeedDocumentCommand(
                    id, typeId, date, NullIfBlank(form["note"]), NullIfBlank(form["title"]), file.FileName, content), ct);
            }
            catch
            {
                await DeleteTempAsync(fileStorage, uploadState);
                throw;
            }

            if (result.IsFailure)
            {
                await DeleteTempAsync(fileStorage, uploadState);
                return result.ToProblem();
            }

            if (uploadState.Pending is PendingFileWrite pending)
            {
                fileStorage.Commit(pending);
                if (!await db.NeedDocuments.AnyAsync(x => x.Id == result.Value, CancellationToken.None))
                {
                    await fileStorage.DeleteCommittedAsync(pending.RelativePath, CancellationToken.None);
                }
            }

            return Results.Ok(new { id = result.Value });
        }).Accepts<IFormFile>("multipart/form-data").RequirePermission(BeneficiariesPermissions.Attachments.Manage).DisableAntiforgery();

        needs.MapDelete("/{id:guid}/documents/{documentId:guid}", async (
            Guid id, Guid documentId, IFileStorage fileStorage, ILoggerFactory loggers,
            ICommandHandler<DeleteNeedDocumentCommand, string> handler, CancellationToken ct) =>
        {
            Result<string> result = await handler.HandleAsync(new DeleteNeedDocumentCommand(id, documentId), ct);
            if (result.IsFailure)
            {
                return result.ToProblem();
            }

            await AttachmentEndpoints.DeleteFileAsync(fileStorage, loggers.CreateLogger<NeedEndpoints>(), result.Value!);
            return Results.NoContent();
        }).RequirePermission(BeneficiariesPermissions.Attachments.Manage);

        RouteGroupBuilder waiting = app.MapGroup("/api/waiting-list").WithTags("Families");
        waiting.MapGet("/", async (
            IQueryHandler<GetWaitingListQuery, IReadOnlyList<WaitingItem>> handler, HttpContext http, CancellationToken ct,
            string kind = "family", string? searchText = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<WaitingItem>> result = await handler.HandleAsync(new GetWaitingListQuery(kind, searchText, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        waiting.MapGet("/counts", async (IQueryHandler<GetWaitingCountsQuery, WaitingCounts> handler, CancellationToken ct) =>
        {
            Result<WaitingCounts> result = await handler.HandleAsync(new GetWaitingCountsQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>The dashboard's query string (04): <c>familyId, beneficiaryId, kind, status, tag, itemId, priority, from, to,
    /// search</c>. A malformed id or date is the framework's 400; an unknown kind / status / tag / priority is the validator's.</summary>
    internal sealed record NeedBoardParams(
        Guid? FamilyId, Guid? BeneficiaryId, string? Kind, string? Status, string? Tag, Guid? ItemId, string? Priority,
        DateOnly? From, DateOnly? To, string? Search, string? Turn)
    {
        public NeedBoardFilter ToFilter() => new(
            FamilyId, BeneficiaryId, NullIfBlank(Kind), NullIfBlank(Status), NullIfBlank(Tag), ItemId, NullIfBlank(Priority), From, To,
            NullIfBlank(Search), NullIfBlank(Turn));
    }

    private static async Task DeleteTempAsync(IFileStorage fileStorage, AttachmentUploadState uploadState)
    {
        if (uploadState.Pending is PendingFileWrite pending)
        {
            await fileStorage.DeleteAsync(pending, CancellationToken.None);
            uploadState.Pending = null;
        }
    }
}
