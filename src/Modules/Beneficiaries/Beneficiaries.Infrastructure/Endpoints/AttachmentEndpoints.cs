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
using Microsoft.Net.Http.Headers;
using SharedKernel;

namespace Beneficiaries.Infrastructure.Endpoints;

/// <summary>BS-A3 (change #2): a beneficiary's attachments. Upload is multipart (<c>file</c> + <c>title</c>), read through
/// <see cref="BoundedStreamReader"/> at 10 MB (one byte more → 413). The content route streams the STORED content type
/// (decided from the checked extension at upload, never a client header) with <c>X-Content-Type-Options: nosniff</c>;
/// an image goes inline, anything else as an attachment, both with an RFC 5987 <c>filename*</c> carrying the original
/// (Arabic) name. Removing deletes the row in the command and the file after it committed (3 tries, then a warning -
/// the row is already gone, so a stray file is only disk space).</summary>
internal sealed class AttachmentEndpoints : IEndpoint
{
    private const long MaxBytes = 10L * 1024 * 1024;

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        foreach (string prefix in new[] { "/api/families" } /* FIX-B1: the /api/beneficiaries alias answers 410 */)
        {
            RouteGroupBuilder attachments = app.MapGroup(prefix + "/{id:guid}/attachments").WithTags("Families");

            attachments.MapGet("/", async (
                Guid id, IQueryHandler<GetAttachmentsQuery, IReadOnlyList<AttachmentItem>> handler, CancellationToken ct) =>
            {
                Result<IReadOnlyList<AttachmentItem>> result = await handler.HandleAsync(new GetAttachmentsQuery(id), ct);
                return result.Match(Results.Ok, r => r.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Attachments.View);

            // The form is read here, not bound as an IFormFile: the binder turns the multipart limit's InvalidDataException
            // (FileStorage:MaxUploadBytes per section) into a bare 400 with no code, and the owner's rule is 413.
            attachments.MapPost("/", async (
                Guid id, HttpRequest request, ICommandHandler<UploadAttachmentCommand, Guid> handler, AttachmentUploadState uploadState,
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

                byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), MaxBytes, ct);
                if (content is null)
                {
                    return Result.Failure(FamilyErrors.AttachmentTooLarge).ToProblem();
                }

                Result<Guid> result;
                try
                {
                    result = await handler.HandleAsync(
                        new UploadAttachmentCommand(id, form["title"].ToString(), file.FileName, content), ct);
                }
                catch
                {
                    // The command rolled back after its save (the decorator) - its temp file is not referenced by any row.
                    await DeleteTempAsync(fileStorage, uploadState);
                    throw;
                }

                if (result.IsFailure)
                {
                    await DeleteTempAsync(fileStorage, uploadState);
                    return result.ToProblem();
                }

                // BS-A8 (L-A): the transaction has committed - only now is the file moved into place. P6: a beneficiary delete
                // that committed in between removed the row; then the file is removed too (the only residual is a file the
                // delete's own cleanup already missed - disk space, nothing else).
                if (uploadState.Pending is PendingFileWrite pending)
                {
                    fileStorage.Commit(pending);
                    if (!await db.Attachments.AnyAsync(a => a.Id == result.Value, CancellationToken.None))
                    {
                        await fileStorage.DeleteCommittedAsync(pending.RelativePath, CancellationToken.None);
                    }
                }

                return Results.Ok(new { id = result.Value });
            }).Accepts<IFormFile>("multipart/form-data").RequirePermission(BeneficiariesPermissions.Attachments.Manage).DisableAntiforgery();

            attachments.MapGet("/{attachmentId:guid}/content", async (
                Guid id, Guid attachmentId, IFileStorage fileStorage, HttpContext http,
                IQueryHandler<GetAttachmentContentQuery, AttachmentContent> handler, CancellationToken ct) =>
            {
                Result<AttachmentContent> result = await handler.HandleAsync(new GetAttachmentContentQuery(id, attachmentId), ct);
                if (result.IsFailure)
                {
                    return result.ToProblem();
                }

                AttachmentContent content = result.Value!;
                string fullPath = fileStorage.ResolveFullPath(content.StoragePath);
                if (!File.Exists(fullPath))
                {
                    return Result.Failure(FamilyErrors.AttachmentFileMissing).ToProblem();
                }

                var disposition = new ContentDispositionHeaderValue(content.IsImage ? "inline" : "attachment");
                disposition.SetHttpFileName(content.OriginalName);
                http.Response.Headers.ContentDisposition = disposition.ToString();
                http.Response.Headers.XContentTypeOptions = "nosniff";
                return Results.File(fullPath, content.ContentType);
            }).RequirePermission(BeneficiariesPermissions.Attachments.View);

            attachments.MapDelete("/{attachmentId:guid}", async (
                Guid id, Guid attachmentId, IFileStorage fileStorage, ILoggerFactory loggers,
                ICommandHandler<RemoveAttachmentCommand, string> handler, CancellationToken ct) =>
            {
                Result<string> result = await handler.HandleAsync(new RemoveAttachmentCommand(id, attachmentId), ct);
                if (result.IsFailure)
                {
                    return result.ToProblem();
                }

                await DeleteFileAsync(fileStorage, loggers.CreateLogger<AttachmentEndpoints>(), result.Value!);
                return Results.NoContent();
            }).RequirePermission(BeneficiariesPermissions.Attachments.Manage);
        }
    }

    private static async Task DeleteTempAsync(IFileStorage fileStorage, AttachmentUploadState uploadState)
    {
        if (uploadState.Pending is PendingFileWrite pending)
        {
            await fileStorage.DeleteAsync(pending, CancellationToken.None);
            uploadState.Pending = null;
        }
    }

    /// <summary>After the row's removal committed. Not cancellable by the request (the row is already gone).</summary>
    internal static async Task DeleteFileAsync(IFileStorage fileStorage, ILogger logger, string storagePath)
    {
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                await fileStorage.DeleteCommittedAsync(storagePath, CancellationToken.None);
                return;
            }
            catch (IOException ex) when (attempt < 3)
            {
                logger.LogDebug(ex, "Attachment file delete attempt {Attempt} failed for {Path}", attempt, storagePath);
                await Task.Delay(200 * attempt);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Attachment file {Path} could not be deleted after its row was removed", storagePath);
                return;
            }
        }
    }
}
