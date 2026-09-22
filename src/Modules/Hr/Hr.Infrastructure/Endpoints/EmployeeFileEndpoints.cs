using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.Employees;
using Hr.Domain.Errors;
using Hr.Infrastructure.Files;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using SharedKernel;

namespace Hr.Infrastructure.Endpoints;

/// <summary>
/// H13 - profile image and contract upload/remove, 4 operations plus one query
/// (<see cref="GetEmployeeFilesQuery"/>, added beyond the plan's own placeholder count - see its
/// own doc comment). Confirmed against Association's real <c>EmployeeFileCommands.cs</c>/
/// <c>EmployeeFileService.cs</c>/<c>FileStorage.cs</c> by a dedicated research pass before writing
/// anything, since this plan's own text has fabricated entire mechanisms before (H8's decorator,
/// H10's Department tree). <c>.DisableAntiforgery()</c> is required on every route here - this
/// solution configures no antiforgery middleware anywhere (confirmed absent), and ASP.NET Core
/// auto-attaches antiforgery metadata to any endpoint binding <c>IFormFile</c>, which throws on
/// the first real multipart request without it (the plan's own upload-hardening checklist,
/// PROGRESS.md's H11 entry, names this explicitly).
/// </summary>
internal sealed class EmployeeFileEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder employees = app.MapGroup("/api/employees").WithTags("Employees");

        employees.MapPost("/{id:guid}/profile-image", async (
            Guid id, IFormFile file, IOptions<FileStorageOptions> fileOptions,
            ICommandHandler<UploadProfileImageCommand, Guid> handler, CancellationToken ct) =>
        {
            byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), fileOptions.Value.MaxUploadBytes, ct);
            if (content is null)
            {
                return Result.Failure<Guid>(EmployeeErrors.ProfileImageTooLarge).ToProblem();
            }

            Result<Guid> result = await handler.HandleAsync(new UploadProfileImageCommand(id, content, file.FileName), ct);
            return result.Match(fileId => Results.Ok(new { id = fileId }), r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.UploadProfileImage).DisableAntiforgery();

        employees.MapPost("/{id:guid}/profile-image/remove", async (
            Guid id, ICommandHandler<RemoveProfileImageCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveProfileImageCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.RemoveProfileImage);

        employees.MapPost("/{id:guid}/contracts", async (
            Guid id, IFormFile file, IOptions<FileStorageOptions> fileOptions,
            ICommandHandler<UploadContractCommand, Guid> handler, CancellationToken ct) =>
        {
            byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), fileOptions.Value.MaxUploadBytes, ct);
            if (content is null)
            {
                return Result.Failure<Guid>(EmployeeErrors.ContractTooLarge).ToProblem();
            }

            Result<Guid> result = await handler.HandleAsync(new UploadContractCommand(id, content, file.FileName), ct);
            return result.Match(fileId => Results.Ok(new { id = fileId }), r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.UploadContract).DisableAntiforgery();

        employees.MapPost("/{id:guid}/contracts/remove", async (
            Guid id, ICommandHandler<RemoveContractCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveContractCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.RemoveContract);

        employees.MapGet("/{id:guid}/files", async (
            Guid id, IQueryHandler<GetEmployeeFilesQuery, IReadOnlyList<EmployeeFileItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<EmployeeFileItem>> result = await handler.HandleAsync(new GetEmployeeFilesQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.View);

        // D2 (FIX-1): the download route the H13 upload/remove/list surface never got. Streams the
        // STORED ContentType (server-determined from the validated extension at upload time - see
        // FileValidation.ContentTypeFor), never a client-supplied header, and always with
        // Content-Disposition: attachment (Results.File sets this whenever fileDownloadName is
        // given) - the magic-byte checks at upload time are prefix-only, so a polyglot with a valid
        // image header could otherwise render inline in a browser tab.
        employees.MapGet("/{id:guid}/files/{fileId:guid}/download", async (
            Guid id, Guid fileId, IFileStorage fileStorage,
            IQueryHandler<GetEmployeeFileDownloadQuery, EmployeeFileDownload> handler, CancellationToken ct) =>
        {
            Result<EmployeeFileDownload> result = await handler.HandleAsync(new GetEmployeeFileDownloadQuery(id, fileId), ct);
            if (result.IsFailure)
            {
                return result.ToProblem();
            }

            EmployeeFileDownload download = result.Value!;
            string fullPath = fileStorage.ResolveFullPath(download.RelativePath);
            if (!File.Exists(fullPath))
            {
                return Result.Failure<EmployeeFileDownload>(EmployeeErrors.FileNotFound).ToProblem();
            }

            return Results.File(fullPath, download.ContentType, download.OriginalName);
        }).RequirePermission(HrPermissions.Employees.View);
    }
}
