using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Csv;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Entries;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>Rev. 2 L5: simple entries under <c>/api/finance/entries</c>. Reads need <c>Finance.Entries.View</c>; writing
/// a draft <c>Entries.Create</c> or <c>Entries.Free</c> (the handler requires Free for E5/E6, 403); approving and rejecting
/// <c>Entries.Approve</c>. The loan write-off request (<c>Finance.Loans.WriteOff</c>) is <c>POST /api/finance/loans/{id}/write-off</c>.</summary>
internal sealed class EntryEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/finance/entries").WithTags("Finance.Entries");
        string[] write = [FinancePermissions.Entries.Create, FinancePermissions.Entries.Free];

        g.MapGet("/", async (HttpContext http, ICurrentUser user, IQueryHandler<GetEntriesQuery, IReadOnlyList<EntryItem>> handler, CancellationToken ct,
                string? template = null, string? status = null, Guid? fundId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
                string? format = null) =>
            await FinanceReportEndpoints.Respond(user, format,
                export => handler.HandleAsync(new GetEntriesQuery(template, status, fundId, from, to, page, pageSize, export), ct),
                EntryCsv.List, _ => "entries.csv", list => ListResults.WriteTotal(list, http)))
            .RequirePermission(FinancePermissions.Entries.View);

        g.MapGet("/open", async (IQueryHandler<GetOpenAmountsQuery, IReadOnlyList<OpenAmountItem>> handler, CancellationToken ct, string side = "weOwe", Guid? fundId = null) =>
            (await handler.HandleAsync(new GetOpenAmountsQuery(side, fundId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Entries.View);

        g.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetEntryQuery, EntryItem> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetEntryQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Entries.View);

        g.MapPost("/preview", async (EntryInput entry, IQueryHandler<PreviewEntryQuery, EntryPreview> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new PreviewEntryQuery(entry), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(write);

        g.MapPost("/", async (EntryInput entry, ICommandHandler<CreateEntryCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CreateEntryCommand(entry), ct)).Match(id => Results.Created($"/api/finance/entries/{id}", new { id }), r => r.ToProblem()))
            .RequireAnyPermission(write);

        g.MapPut("/{id:guid}", async (Guid id, EntryInput entry, ICommandHandler<UpdateEntryCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateEntryCommand(id, entry), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequireAnyPermission(write);

        g.MapPost("/{id:guid}/submit", async (Guid id, ICommandHandler<SubmitEntryCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SubmitEntryCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequireAnyPermission(write);

        g.MapPost("/{id:guid}/approve", async (Guid id, ICommandHandler<ApproveEntryCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ApproveEntryCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Entries.Approve);

        g.MapPost("/{id:guid}/reject", async (Guid id, ReasonRequest request, ICommandHandler<RejectEntryCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RejectEntryCommand(id, request.Reason), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Entries.Approve);

        g.MapPost("/{id:guid}/cancel", async (Guid id, ICommandHandler<CancelEntryCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelEntryCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequireAnyPermission([.. write, FinancePermissions.Entries.Approve]);

        g.MapPost("/{id:guid}/reverse", async (Guid id, ReasonRequest request, ICommandHandler<ReverseEntryCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReverseEntryCommand(id, request.Reason), ct)).Match(mid => Results.Created($"/api/finance/entries/{mid}", new { id = mid }), r => r.ToProblem()))
            .RequireAnyPermission(write);

        g.MapPut("/{id:guid}/attachment", async (
            Guid id, IFormFile file, IOptions<FileStorageOptions> fileOptions, ICommandHandler<UploadEntryAttachmentCommand> handler, CancellationToken ct) =>
        {
            byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), fileOptions.Value.MaxUploadBytes, ct);
            if (content is null)
            {
                return Result.Failure(TransactionErrors.AttachmentTooLarge).ToProblem();
            }

            return (await handler.HandleAsync(new UploadEntryAttachmentCommand(id, content, file.FileName), ct)).Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(write).DisableAntiforgery();

        g.MapDelete("/{id:guid}/attachment", async (Guid id, ICommandHandler<RemoveEntryAttachmentCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RemoveEntryAttachmentCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequireAnyPermission(write);

        g.MapGet("/{id:guid}/attachment", async (Guid id, IQueryHandler<GetEntryAttachmentQuery, EntryAttachmentFile> handler, CancellationToken ct) =>
        {
            Result<EntryAttachmentFile> result = await handler.HandleAsync(new GetEntryAttachmentQuery(id), ct);
            return result.Match(f => Results.File(f.FullPath, f.ContentType, f.FileName), r => r.ToProblem());
        }).RequirePermission(FinancePermissions.Entries.View);

        // §3.3: the loan write-off request - a reason and an optional attachment (multipart form).
        app.MapPost("/api/finance/loans/{id:guid}/write-off", async (
                Guid id, [FromForm] string reason, IFormFile? file, IOptions<FileStorageOptions> fileOptions,
                ICommandHandler<RequestLoanWriteOffCommand, Guid> handler, CancellationToken ct) =>
            {
                byte[]? content = null;
                if (file is not null)
                {
                    content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), fileOptions.Value.MaxUploadBytes, ct);
                    if (content is null)
                    {
                        return Result.Failure(TransactionErrors.AttachmentTooLarge).ToProblem();
                    }
                }

                return (await handler.HandleAsync(new RequestLoanWriteOffCommand(id, reason, content, file?.FileName), ct))
                    .Match(eid => Results.Created($"/api/finance/entries/{eid}", new { id = eid }), r => r.ToProblem());
            })
            .WithTags("Finance.Loans")
            .RequirePermission(FinancePermissions.Loans.WriteOff)
            .DisableAntiforgery();
    }

    private sealed record ReasonRequest(string Reason);
}

/// <summary>The entry register as CSV: Arabic headers, enum values through <see cref="FinanceEnumLabels"/>, cells through
/// <see cref="CsvFormat"/>.</summary>
internal static class EntryCsv
{
    public static string List(IReadOnlyList<EntryItem> rows)
    {
        var lines = new List<string>
        {
            CsvFormat.Row("الرقم", "القالب", "التاريخ", "المبلغ", "من", "إلى", "البند (من)", "البند (إلى)", "الطرف", "الصندوق", "المفتوح", "الوصف", "السبب",
                "المرجع", "الحالة", "الأثر"),
        };
        foreach (EntryItem e in rows)
        {
            lines.Add(CsvFormat.Row(
                e.Number, FinanceEnumLabels.Ar<EntryTemplate>(e.Template), e.Date, e.Amount, FinanceEnumLabels.Ar<EntryPlace>(e.FromPlace),
                FinanceEnumLabels.Ar<EntryPlace>(e.ToPlace), e.FromCategoryNameAr, e.ToCategoryNameAr, e.PartyName, e.FundNameAr, e.OpenAmount, e.Description,
                e.Reason, e.Reference, FinanceEnumLabels.Ar<EntryStatus>(e.Status), e.Sentence));
        }

        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }
}
