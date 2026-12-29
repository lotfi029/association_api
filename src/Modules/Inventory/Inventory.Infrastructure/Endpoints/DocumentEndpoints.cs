using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Documents;
using Inventory.Contracts.Warehouses;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>
/// INV3 (plan P3): the five documents share one set of routes - <c>/api/inventory/{opening-balances | purchase-receipts |
/// stock-issues | stock-transfers | stock-adjustments}</c> - each gated by its type's permissions (OB: OpeningBalances.*;
/// PR / SI / ST: StockEntries.*; SA: StockCounts.*, plus Adjustments.Approve above the threshold). <c>/documents</c> lists
/// all five. The kitchen-store alternatives are gone (C3): every route needs the inventory permission itself.
/// </summary>
internal sealed class DocumentEndpoints : IEndpoint
{
    private static readonly (string Route, string Type, string View, string Create, string Submit, string Cancel, string Attach)[] Types =
    [
        ("opening-balances", "OpeningBalance", InventoryPermissions.OpeningBalances.View, InventoryPermissions.OpeningBalances.Create,
            InventoryPermissions.OpeningBalances.Submit, InventoryPermissions.OpeningBalances.Cancel, InventoryPermissions.OpeningBalances.Create),
        ("purchase-receipts", "PurchaseReceipt", InventoryPermissions.StockEntries.View, InventoryPermissions.StockEntries.Create,
            InventoryPermissions.StockEntries.Submit, InventoryPermissions.StockEntries.Cancel, InventoryPermissions.StockEntries.Attach),
        ("stock-issues", "StockIssue", InventoryPermissions.StockEntries.View, InventoryPermissions.StockEntries.Create,
            InventoryPermissions.StockEntries.Submit, InventoryPermissions.StockEntries.Cancel, InventoryPermissions.StockEntries.Attach),
        ("stock-transfers", "StockTransfer", InventoryPermissions.StockEntries.View, InventoryPermissions.StockEntries.Create,
            InventoryPermissions.StockEntries.Submit, InventoryPermissions.StockEntries.Cancel, InventoryPermissions.StockEntries.Attach),
        ("stock-adjustments", "StockAdjustment", InventoryPermissions.StockCounts.View, InventoryPermissions.StockCounts.Create,
            InventoryPermissions.StockCounts.Submit, InventoryPermissions.StockCounts.Submit, InventoryPermissions.StockCounts.Create),
    ];

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        foreach ((string route, string type, string view, string create, string submit, string cancel, string attach) in Types)
        {
            // INV3-W AF-8: every write by id checks If-Match and returns the new version as ETag.
            RouteGroupBuilder g = app.MapGroup($"/api/inventory/{route}").WithTags("Inventory.Documents").AddEndpointFilter<Documents.DocumentVersionFilter>();

            g.MapGet("/", async (
                IQueryHandler<GetDocumentsQuery, IReadOnlyList<DocumentSummary>> handler, HttpContext http, CancellationToken ct,
                string? status = null, Guid? warehouseId = null, DateOnly? from = null, DateOnly? to = null, string? search = null,
                Guid? supplierId = null, Guid? familyId = null, bool? isReturn = null, int? page = null, int? pageSize = null,
                Guid? purchaseOrderId = null, string? receiptKind = null, bool? waiting = null, Guid? itemId = null) =>
                (await handler.HandleAsync(new GetDocumentsQuery(type, status, warehouseId, from, to, search, supplierId, familyId, isReturn, page, pageSize, purchaseOrderId, receiptKind, Waiting: waiting, ItemId: itemId), ct))
                    .Match(list => ListResults.Ok(list, http), r => r.ToProblem()))
                .RequirePermission(view);

            g.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetDocumentQuery, DocumentDetail> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new GetDocumentQuery(type, id), ct)).Match(Results.Ok, r => r.ToProblem()))
                .RequirePermission(view);

            g.MapGet("/{id:guid}/preview", async (Guid id, IQueryHandler<PreviewDocumentQuery, DocumentPreview> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new PreviewDocumentQuery(type, id), ct)).Match(p => Results.Ok(InWords(p)), r => r.ToProblem()))
                .RequirePermission(view);

            // association_docs#238: what a document that is only typed would do; the form asks as it is filled in.
            g.MapPost("/preview", async (PreviewRequest request, IQueryHandler<PreviewDraftQuery, DocumentPreview> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new PreviewDraftQuery(type, request.Header, request.Lines, request.ReturnAgainstId), ct)).Match(p => Results.Ok(InWords(p)), r => r.ToProblem()))
                .RequirePermission(create);

            g.MapPost("/", async (CreateRequest request, ICommandHandler<CreateDocumentCommand, DocumentCreated> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new CreateDocumentCommand(type, request.Header, request.Lines), ct))
                    .Match(d => Results.Created($"/api/inventory/{route}/{d.Id}", d), r => r.ToProblem()))
                .RequirePermission(create);

            g.MapPut("/{id:guid}", async (Guid id, DocumentHeaderInput header, ICommandHandler<UpdateDocumentHeaderCommand> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new UpdateDocumentHeaderCommand(type, id, header), ct)).Match(Results.NoContent, r => r.ToProblem()))
                .RequirePermission(create);

            g.MapPut("/{id:guid}/lines", async (Guid id, LinesRequest request, ICommandHandler<ReplaceDocumentLinesCommand> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new ReplaceDocumentLinesCommand(type, id, request.Lines ?? []), ct)).Match(Results.NoContent, r => r.ToProblem()))
                .RequirePermission(create);

            g.MapDelete("/{id:guid}", async (Guid id, ICommandHandler<DeleteDocumentCommand> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new DeleteDocumentCommand(type, id), ct)).Match(Results.NoContent, r => r.ToProblem()))
                .RequirePermission(create);

            g.MapPost("/{id:guid}/submit", async (Guid id, ICommandHandler<SubmitDocumentCommand, DocumentCreated> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new SubmitDocumentCommand(type, id), ct)).Match(Results.Ok, r => r.ToProblem()))
                .RequirePermission(submit);

            g.MapPost("/{id:guid}/cancel", async (Guid id, ReasonRequest request, ICommandHandler<CancelDocumentCommand, DocumentCreated> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new CancelDocumentCommand(type, id, request.Reason ?? string.Empty), ct)).Match(Results.Ok, r => r.ToProblem()))
                .RequirePermission(cancel);

            g.MapPost("/{id:guid}/amend", async (Guid id, ICommandHandler<AmendDocumentCommand, DocumentCreated> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new AmendDocumentCommand(type, id), ct)).Match(d => Results.Created($"/api/inventory/{route}/{d.Id}", d), r => r.ToProblem()))
                .RequirePermission(create);

            g.MapPost("/{id:guid}/attachments", async (
                Guid id, IFormFile file, [FromForm] string? kind, IOptions<FileStorageOptions> fileOptions,
                ICommandHandler<UploadDocumentAttachmentCommand, Guid> handler, CancellationToken ct) =>
            {
                byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), fileOptions.Value.MaxUploadBytes, ct);
                if (content is null)
                {
                    return Results.Problem(statusCode: 413, title: "File too large", detail: "حجم الملف أكبر من المسموح.");
                }

                Result<Guid> result = await handler.HandleAsync(new UploadDocumentAttachmentCommand(type, id, kind ?? "Proof", content, file.FileName), ct);
                return result.Match(attachmentId => Results.Ok(new { id = attachmentId }), r => r.ToProblem());
            }).RequirePermission(attach).DisableAntiforgery();

            g.MapDelete("/{id:guid}/attachments/{attachmentId:guid}", async (
                Guid id, Guid attachmentId, ICommandHandler<RemoveDocumentAttachmentCommand> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new RemoveDocumentAttachmentCommand(type, id, attachmentId), ct)).Match(Results.NoContent, r => r.ToProblem()))
                .RequirePermission(attach);

            g.MapGet("/{id:guid}/attachments/{attachmentId:guid}/download", async (
                Guid id, Guid attachmentId, IQueryHandler<GetDocumentAttachmentFileQuery, DocumentAttachmentFile> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new GetDocumentAttachmentFileQuery(type, id, attachmentId), ct))
                    .Match(f => Results.File(f.FullPath, f.ContentType, f.FileName), r => r.ToProblem()))
                .RequirePermission(view);

            if (type is "PurchaseReceipt" or "StockIssue")
            {
                g.MapPost("/{id:guid}/return", async (Guid id, ICommandHandler<CreateReturnCommand, DocumentCreated> handler, CancellationToken ct) =>
                    (await handler.HandleAsync(new CreateReturnCommand(type, id), ct)).Match(d => Results.Created($"/api/inventory/{route}/{d.Id}", d), r => r.ToProblem()))
                    .RequirePermission(create);
            }

            if (type == "StockTransfer")
            {
                g.MapPost("/{id:guid}/dispatch", async (Guid id, ICommandHandler<DispatchTransferCommand, DocumentCreated> handler, CancellationToken ct) =>
                    (await handler.HandleAsync(new DispatchTransferCommand(id), ct)).Match(Results.Ok, r => r.ToProblem()))
                    .RequirePermission(submit);

                g.MapPost("/{id:guid}/receive", async (Guid id, ReceiveRequest request, ICommandHandler<ReceiveTransferCommand, DocumentCreated> handler, CancellationToken ct) =>
                    (await handler.HandleAsync(new ReceiveTransferCommand(id, request.Lines, request.ShortfallReason), ct)).Match(Results.Ok, r => r.ToProblem()))
                    .RequirePermission(InventoryPermissions.StockEntries.Receive);
            }

            if (type == "StockAdjustment")
            {
                g.MapPost("/{id:guid}/load-lines", async (Guid id, LoadLinesRequest request, ICommandHandler<LoadAdjustmentLinesCommand, int> handler, CancellationToken ct) =>
                    (await handler.HandleAsync(new LoadAdjustmentLinesCommand(id, request.GroupId, request.ItemIds), ct)).Match(n => Results.Ok(new { lines = n }), r => r.ToProblem()))
                    .RequirePermission(create);
            }
        }

        app.MapGet("/api/inventory/documents", async (
            IQueryHandler<GetDocumentsQuery, IReadOnlyList<DocumentSummary>> handler, HttpContext http, CancellationToken ct,
            string? docType = null, string? status = null, Guid? warehouseId = null, DateOnly? from = null, DateOnly? to = null, string? search = null,
            Guid? supplierId = null, Guid? familyId = null, bool? isReturn = null, int? page = null, int? pageSize = null,
            Guid? purchaseOrderId = null, string? receiptKind = null, bool? createdByMe = null, bool? waiting = null, Guid? itemId = null) =>
            (await handler.HandleAsync(new GetDocumentsQuery(docType, status, warehouseId, from, to, search, supplierId, familyId, isReturn, page, pageSize, purchaseOrderId, receiptKind, createdByMe, waiting, itemId), ct))
                .Match(list => ListResults.Ok(list, http), r => r.ToProblem()))
            .RequireAnyPermission(InventoryPermissions.StockEntries.View, InventoryPermissions.StockCounts.View, InventoryPermissions.OpeningBalances.View)
            .WithTags("Inventory.Documents");

        // INV3-W AF-1 (WC1): one document by id, whatever its type - the search and activity links carry no type. Any of the
        // five View permissions passes the route; the handler answers 404 for a type the caller can't view.
        app.MapGet("/api/inventory/documents/{id:guid}", async (Guid id, IQueryHandler<GetDocumentQuery, DocumentDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetDocumentQuery(null, id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(InventoryPermissions.StockEntries.View, InventoryPermissions.StockCounts.View, InventoryPermissions.OpeningBalances.View)
            .WithTags("Inventory.Documents");

        // INV3-W AF-4 (WC2): a family's issues across every warehouse (the family page's «التوزيعات»); INV2's by-family gate.
        app.MapGet("/api/inventory/families/{familyId:guid}/issues", async (
            Guid familyId, IQueryHandler<GetFamilyIssuesQuery, IReadOnlyList<FamilyIssueItem>> handler, HttpContext http, CancellationToken ct,
            int? page = null, int? pageSize = null) =>
            (await handler.HandleAsync(new GetFamilyIssuesQuery(familyId, page, pageSize), ct)).Match(list => ListResults.Ok(list, http), r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.StockEntries.View)
            .WithTags("Inventory.Documents");

        // D2: the warehouse's "incoming transfers wait for a receive" flag (warehouse administration, org-wide).
        app.MapPut("/api/inventory/warehouses/{id:guid}/require-receiving", async (
            Guid id, RequireReceivingRequest request, ICommandHandler<SetWarehouseRequireReceivingCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetWarehouseRequireReceivingCommand(id, request.RequireReceiving), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(InventoryPermissions.Warehouses.Update).WithTags("Inventory.Warehouses");
    }

    /// <summary>The problems as a reader sees them: sentences, never codes.</summary>
    private static DocumentPreview InWords(DocumentPreview p) => p with
    {
        Problems = [.. (p.ProblemErrors ?? []).Select(e => e.LocalizedMessage())],
        LineProblems = [.. p.LineProblems.Select(l => l.Error is { } why ? l with { Message = why.LocalizedMessage() } : l)],
    };

    private sealed record CreateRequest(DocumentHeaderInput Header, IReadOnlyList<DocumentLineInput>? Lines);

    private sealed record PreviewRequest(DocumentHeaderInput Header, IReadOnlyList<DocumentLineInput>? Lines, Guid? ReturnAgainstId = null);

    private sealed record LinesRequest(IReadOnlyList<DocumentLineInput>? Lines);

    private sealed record ReasonRequest(string? Reason);

    private sealed record ReceiveRequest(IReadOnlyList<ReceiveLineInput>? Lines, string? ShortfallReason);

    private sealed record LoadLinesRequest(Guid? GroupId, IReadOnlyList<Guid>? ItemIds);

    private sealed record RequireReceivingRequest(bool RequireReceiving);
}
