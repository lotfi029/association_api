using Beneficiaries.Contracts;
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

/// <summary>FC A3 (plan §4): the needs.
/// <list type="bullet">
/// <item>Tree: <c>GET /api/need-categories/tree</c> (Settings.View, with inactive), <c>POST /api/need-categories</c>,
/// <c>PUT /{id}</c>, <c>POST /{id}/active</c> (Settings.Update); the picker <c>GET /api/families/lookups/need-tree</c>
/// (Beneficiaries.View, active only).</item>
/// <item>Needs: <c>GET /api/families/{id}/needs?rootId&amp;beneficiaryId&amp;status</c>, <c>GET /api/needs/{id}</c> (View);
/// <c>POST /api/families/{id}/need-lines</c>, <c>PUT /api/need-lines/{id}</c>, <c>POST /api/need-lines/{id}/status</c>,
/// <c>DELETE /api/need-lines/{id}</c>, <c>PUT /api/needs/{id}</c> (Update).</item>
/// <item>Documents: <c>POST /api/needs/{id}/documents</c> (multipart), <c>DELETE /api/needs/{id}/documents/{docId}</c>
/// (Attachments.Manage) - the attachment pipeline's rules, the file moved/deleted after commit.</item>
/// <item>Waiting list: <c>GET /api/waiting-list?kind=family|beneficiary|line</c>, <c>GET /api/waiting-list/counts</c> (View).</item>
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
        }).RequirePermission(BorrowedSettingsPermissions.View);

        tree.MapPost("/", async (NeedCategoryRequest request, ICommandHandler<CreateNeedCategoryCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new CreateNeedCategoryCommand(request), ct);
            return result.Match(id => Results.Created($"/api/need-categories/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.Update);

        tree.MapPut("/{id:guid}", async (Guid id, NeedCategoryRequest request, ICommandHandler<UpdateNeedCategoryCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateNeedCategoryCommand(id, request), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.Update);

        tree.MapPost("/{id:guid}/active", async (Guid id, NeedCategoryActiveRequest request, ICommandHandler<SetNeedCategoryActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetNeedCategoryActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.Update);

        RouteGroupBuilder families = app.MapGroup("/api/families").WithTags("Families");
        families.MapGet("/lookups/need-tree", async (IQueryHandler<GetNeedTreeQuery, IReadOnlyList<NeedCategoryNode>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<NeedCategoryNode>> result = await handler.HandleAsync(new GetNeedTreeQuery(false), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapGet("/{id:guid}/needs", async (
            Guid id, IQueryHandler<GetFamilyNeedsQuery, IReadOnlyList<NeedDto>> handler, CancellationToken ct,
            Guid? rootId = null, Guid? beneficiaryId = null, string? status = null) =>
        {
            Result<IReadOnlyList<NeedDto>> result = await handler.HandleAsync(new GetFamilyNeedsQuery(id, rootId, beneficiaryId, status), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapPost("/{id:guid}/need-lines", async (
            Guid id, NeedLineInput request, ICommandHandler<AddNeedLineCommand, AddNeedLineResult> handler, CancellationToken ct) =>
        {
            Result<AddNeedLineResult> result = await handler.HandleAsync(new AddNeedLineCommand(id, request), ct);
            return result.Match(r => Results.Created($"/api/needs/{r.NeedId}", r), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        // SPM (plan §4.4, §3.1): the household's «بنود كفالة» with this month's coverage, and «+ بند كفالة» (saved «انتظار»).
        families.MapGet("/{id:guid}/sponsorship-needs", async (
            Guid id, IQueryHandler<GetFamilySponsorshipNeedsQuery, IReadOnlyList<FamilySponsorshipNeed>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<FamilySponsorshipNeed>> result = await handler.HandleAsync(new GetFamilySponsorshipNeedsQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapPost("/{id:guid}/sponsorship-needs", async (
            Guid id, AddSponsorshipNeedRequest request, ISponsorshipNeedDirectory directory,
            ICommandHandler<AddNeedLineCommand, AddNeedLineResult> handler, BeneficiariesDbContext db, CancellationToken ct) =>
        {
            if (request.MonthlyAmount <= 0 || request.MonthlyAmount > 10_000_000m || decimal.Round(request.MonthlyAmount, 2) != request.MonthlyAmount)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["monthlyAmount"] = ["أدخل مبلغًا أكبر من صفر."] });
            }

            if (!await directory.IsSponsorableCategoryAsync(request.CategoryId, ct))
            {
                return Result.Failure(CaseDataErrors.NeedNotSponsorable).ToProblem();
            }

            Guid rootId = await SponsorshipNeedRoot.OfAsync(db, request.CategoryId, ct);
            NeedLineInput line = new(
                rootId, request.BeneficiaryId, request.CategoryId, null, 1m, null, request.MonthlyAmount, "Monthly", null, null, null,
                string.IsNullOrWhiteSpace(request.Priority) ? "Normal" : request.Priority, "Waiting", null);
            Result<AddNeedLineResult> result = await handler.HandleAsync(new AddNeedLineCommand(id, line), ct);
            return result.Match(r => Results.Created($"/api/needs/{r.NeedId}", r), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        RouteGroupBuilder needs = app.MapGroup("/api/needs").WithTags("Families");
        needs.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetNeedQuery, NeedDto> handler, CancellationToken ct) =>
        {
            Result<NeedDto> result = await handler.HandleAsync(new GetNeedQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        needs.MapPut("/{id:guid}", async (Guid id, NeedEditRequest request, ICommandHandler<UpdateNeedCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateNeedCommand(id, request), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        RouteGroupBuilder lines = app.MapGroup("/api/need-lines").WithTags("Families");
        lines.MapPut("/{id:guid}", async (Guid id, NeedLineEdit request, ICommandHandler<UpdateNeedLineCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateNeedLineCommand(id, request), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        lines.MapPost("/{id:guid}/status", async (Guid id, NeedLineStatusRequest request, ICommandHandler<ChangeNeedLineStatusCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ChangeNeedLineStatusCommand(id, request), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        lines.MapDelete("/{id:guid}", async (
            Guid id, ICommandHandler<DeleteNeedLineCommand, IReadOnlyList<string>> handler, IFileStorage fileStorage, ILoggerFactory loggers, CancellationToken ct) =>
        {
            Result<IReadOnlyList<string>> result = await handler.HandleAsync(new DeleteNeedLineCommand(id), ct);
            if (result.IsFailure)
            {
                return result.ToProblem();
            }

            // RVF: the documents removed with the need's last line - their files go after the commit, like every attachment delete.
            foreach (string path in result.Value!)
            {
                await AttachmentEndpoints.DeleteFileAsync(fileStorage, loggers.CreateLogger<NeedEndpoints>(), path);
            }

            return Results.NoContent();
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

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

            Guid? lineId = Guid.TryParse(form["needLineId"], out Guid l) ? l : null;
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
                    id, typeId, lineId, date, NullIfBlank(form["note"]), NullIfBlank(form["title"]), file.FileName, content), ct);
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

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static async Task DeleteTempAsync(IFileStorage fileStorage, AttachmentUploadState uploadState)
    {
        if (uploadState.Pending is PendingFileWrite pending)
        {
            await fileStorage.DeleteAsync(pending, CancellationToken.None);
            uploadState.Pending = null;
        }
    }
}

/// <summary>SPM: the root of a need-tree node (the need's CategoryId is always the root).</summary>
internal static class SponsorshipNeedRoot
{
    public static async Task<Guid> OfAsync(BeneficiariesDbContext db, Guid categoryId, CancellationToken ct)
    {
        Dictionary<Guid, Guid?> parents = await db.NeedCategories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.ParentId, ct);
        Guid id = categoryId;
        while (parents.TryGetValue(id, out Guid? parent) && parent is Guid p)
        {
            id = p;
        }

        return id;
    }
}
