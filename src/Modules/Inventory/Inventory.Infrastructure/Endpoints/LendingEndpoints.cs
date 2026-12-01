using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Lending;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>LR (plan §6, §9, §11): the lending &amp; retirement routes. Lists are bare arrays + <c>X-Total-Count</c>, 0-based
/// paging (≤ 200). Writes on units, lendings and returns need <c>Inventory.Lending.Manage</c>; retirement has its own pair.</summary>
internal sealed class LendingEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        MapUnits(app.MapGroup("/api/inventory/lendable-units").WithTags("Inventory.Lending"));
        MapLendings(app.MapGroup("/api/inventory/lendings").WithTags("Inventory.Lending"));
        MapReturns(app.MapGroup("/api/inventory/lending-returns").WithTags("Inventory.Lending"));
        MapRetirement(app.MapGroup("/api/inventory/retirement-requests").WithTags("Inventory.Retirement"));
        MapAttachments(app.MapGroup("/api/inventory/lending-attachments").WithTags("Inventory.Lending"));
        MapItemPage(app);
    }

    private static IResult File(HttpContext http, LendingFile file)
    {
        var disposition = new ContentDispositionHeaderValue("attachment");
        disposition.SetHttpFileName(file.FileName);
        http.Response.Headers.ContentDisposition = disposition.ToString();
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(file.Content, file.ContentType);
    }

    private static void MapLendings(RouteGroupBuilder lendings)
    {
        lendings.MapGet("/", async (
            IQueryHandler<GetLendingsQuery, IReadOnlyList<LendingSummary>> handler, HttpContext http, CancellationToken ct,
            string? status = null, string? periodType = null, string? due = null, Guid? warehouseId = null, Guid? supplierId = null,
            Guid? familyId = null, Guid? productId = null, DateOnly? from = null, DateOnly? to = null, string? search = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<LendingSummary>> result = await handler.HandleAsync(
                new GetLendingsQuery(status, periodType, due, warehouseId, supplierId, familyId, productId, from, to, search, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        lendings.MapGet("/dashboard", async (
            IQueryHandler<GetLendingDashboardQuery, LendingDashboard> handler, CancellationToken ct, Guid? warehouseId = null, Guid? productId = null) =>
        {
            Result<LendingDashboard> result = await handler.HandleAsync(new GetLendingDashboardQuery(warehouseId, productId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        // INV3 (plan §2b): «سجل الصنف» is replaced by the lending item page; the old route is an alias for one release and
        // answers the page's overview body.
        lendings.MapGet("/products/{productId:guid}/history", async (
            Guid productId, IQueryHandler<GetLendingItemOverviewQuery, LendingItemOverview> handler, CancellationToken ct) =>
        {
            Result<LendingItemOverview> result = await handler.HandleAsync(new GetLendingItemOverviewQuery(productId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        lendings.MapGet("/reports/utilisation", async (
            IQueryHandler<GetLendingUtilisationQuery, IReadOnlyList<LendingUtilisationRow>> handler, CancellationToken ct,
            Guid? productId = null, Guid? warehouseId = null, DateOnly? from = null, DateOnly? to = null) =>
        {
            Result<IReadOnlyList<LendingUtilisationRow>> result = await handler.HandleAsync(new GetLendingUtilisationQuery(productId, warehouseId, from, to), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        lendings.MapGet("/reports/by-donor", async (
            IQueryHandler<GetLendingByDonorQuery, IReadOnlyList<LendingByDonorRow>> handler, CancellationToken ct, Guid? supplierId = null, Guid? warehouseId = null) =>
        {
            Result<IReadOnlyList<LendingByDonorRow>> result = await handler.HandleAsync(new GetLendingByDonorQuery(supplierId, warehouseId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        lendings.MapGet("/suppliers/{supplierId:guid}/units", async (
            Guid supplierId, IQueryHandler<GetSupplierLendableUnitsQuery, SupplierLendingUnits> handler, CancellationToken ct) =>
        {
            Result<SupplierLendingUnits> result = await handler.HandleAsync(new GetSupplierLendableUnitsQuery(supplierId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Lending.View, Suppliers.Contracts.SuppliersPermissions.Suppliers.View, global::Beneficiaries.Contracts.BeneficiariesPermissions.Sponsorships.View);

        lendings.MapGet("/period-default", async (
            IQueryHandler<GetLendingPeriodDefaultQuery, LendingPeriodDefault> handler, CancellationToken ct, string? productIds = null) =>
        {
            List<Guid> ids = [.. (productIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => Guid.TryParse(x, out Guid g) ? g : Guid.Empty).Where(g => g != Guid.Empty)];
            Result<LendingPeriodDefault> result = await handler.HandleAsync(new GetLendingPeriodDefaultQuery(ids), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        lendings.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetLendingQuery, LendingDetail> handler, CancellationToken ct) =>
        {
            Result<LendingDetail> result = await handler.HandleAsync(new GetLendingQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        lendings.MapGet("/{id:guid}/timeline", async (Guid id, IQueryHandler<GetLendingTimelineQuery, IReadOnlyList<LendingTimelineItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<LendingTimelineItem>> result = await handler.HandleAsync(new GetLendingTimelineQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        lendings.MapGet("/{id:guid}/pledge.pdf", async (
            Guid id, HttpContext http, IQueryHandler<GetLendingPledgePdfQuery, LendingFile> handler, CancellationToken ct) =>
        {
            Result<LendingFile> result = await handler.HandleAsync(new GetLendingPledgePdfQuery(id), ct);
            return result.IsFailure ? result.ToProblem() : File(http, result.Value!);
        }).RequirePermission(InventoryPermissions.Lending.View);

        lendings.MapPost("/", async (CreateLendingCommand command, ICommandHandler<CreateLendingCommand, LendingCreated> handler, CancellationToken ct) =>
        {
            Result<LendingCreated> result = await handler.HandleAsync(command, ct);
            return result.Match(created => Results.Created($"/api/inventory/lendings/{created.Id}", created), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage);

        // LR-FIX-1 «قرض قائم»: devices already with a household when the system started (manager only).
        lendings.MapPost("/opening", async (
            CreateOpeningLendingCommand command, ICommandHandler<CreateOpeningLendingCommand, LendingCreated> handler, CancellationToken ct) =>
        {
            Result<LendingCreated> result = await handler.HandleAsync(command, ct);
            return result.Match(created => Results.Created($"/api/inventory/lendings/{created.Id}", created), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage).RequirePermission(InventoryPermissions.Retirement.Approve);

        lendings.MapPut("/{id:guid}", async (Guid id, UpdateLendingRequest request, ICommandHandler<UpdateLendingCommand, IReadOnlyList<string>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<string>> result = await handler.HandleAsync(new UpdateLendingCommand(
                id, request.BeneficiaryId, request.NeedLineId, request.Purpose, request.PeriodType, request.LentOn, request.ExpectedReturnDate,
                request.ReceiverName, request.ReceiverNationalId, request.ReceiverPhone, request.Notes), ct);
            return result.Match(w => Results.Ok(new { warnings = w }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage);

        lendings.MapPost("/{id:guid}/items", async (Guid id, AddItemRequest request, ICommandHandler<AddLendingItemCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new AddLendingItemCommand(id, request.UnitId, request.Notes), ct);
            return result.Match(itemId => Results.Ok(new { id = itemId }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage);

        lendings.MapDelete("/items/{itemId:guid}", async (Guid itemId, ICommandHandler<RemoveLendingItemCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveLendingItemCommand(itemId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage);

        lendings.MapPut("/{id:guid}/cancel", async (Guid id, ReasonRequest request, ICommandHandler<CancelLendingCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelLendingCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage);

        lendings.MapPut("/{id:guid}/handover", async (Guid id, HandOverRequest? request, ICommandHandler<HandOverLendingCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new HandOverLendingCommand(id, request?.LentOn), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage);

        lendings.MapPut("/{id:guid}/period", async (Guid id, PeriodRequest request, ICommandHandler<ChangeLendingPeriodCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ChangeLendingPeriodCommand(id, request.ChangeType, request.NewDate, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage);

        lendings.MapPost("/{id:guid}/returns", async (
            Guid id, ReturnRequest request, ICommandHandler<RecordLendingReturnCommand, LendingReturnCreated> handler, CancellationToken ct) =>
        {
            Result<LendingReturnCreated> result = await handler.HandleAsync(
                new RecordLendingReturnCommand(id, request.ReturnedOn, request.ReturnedByName, request.WarehouseId, request.Notes, request.Lines), ct);
            return result.Match(created => Results.Created($"/api/inventory/lending-returns/{created.Id}", created), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage);

        lendings.MapPost("/{id:guid}/attachments", async (
            Guid id, IFormFile file, IOptions<FileStorageOptions> fileOptions, ICommandHandler<UploadLendingAttachmentCommand, Guid> handler, CancellationToken ct,
            string? kind = null) =>
        {
            byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), fileOptions.Value.MaxUploadBytes, ct);
            if (content is null)
            {
                return Results.Problem(statusCode: 413, title: "File.TooLarge", detail: "حجم الملف أكبر من المسموح.");
            }

            Result<Guid> result = await handler.HandleAsync(new UploadLendingAttachmentCommand("Lending", id, kind ?? "Pledge", content, file.FileName), ct);
            return result.Match(fileId => Results.Ok(new { id = fileId }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage).DisableAntiforgery();
    }

    private static void MapReturns(RouteGroupBuilder returns)
    {
        returns.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetLendingReturnQuery, LendingReturnDetail> handler, CancellationToken ct) =>
        {
            Result<LendingReturnDetail> result = await handler.HandleAsync(new GetLendingReturnQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        returns.MapGet("/{id:guid}/receipt.pdf", async (
            Guid id, HttpContext http, IQueryHandler<GetLendingReturnReceiptPdfQuery, LendingFile> handler, CancellationToken ct) =>
        {
            Result<LendingFile> result = await handler.HandleAsync(new GetLendingReturnReceiptPdfQuery(id), ct);
            return result.IsFailure ? result.ToProblem() : File(http, result.Value!);
        }).RequirePermission(InventoryPermissions.Lending.View);

        returns.MapPost("/{id:guid}/attachments", async (
            Guid id, IFormFile file, IOptions<FileStorageOptions> fileOptions, ICommandHandler<UploadLendingAttachmentCommand, Guid> handler, CancellationToken ct) =>
        {
            byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), fileOptions.Value.MaxUploadBytes, ct);
            if (content is null)
            {
                return Results.Problem(statusCode: 413, title: "File.TooLarge", detail: "حجم الملف أكبر من المسموح.");
            }

            Result<Guid> result = await handler.HandleAsync(new UploadLendingAttachmentCommand("LendingReturn", id, "Photo", content, file.FileName), ct);
            return result.Match(fileId => Results.Ok(new { id = fileId }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage).DisableAntiforgery();
    }

    private static void MapRetirement(RouteGroupBuilder requests)
    {
        requests.MapGet("/", async (
            IQueryHandler<GetRetirementRequestsQuery, IReadOnlyList<RetirementSummary>> handler, HttpContext http, CancellationToken ct,
            string? status = null, string? reason = null, Guid? warehouseId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<RetirementSummary>> result = await handler.HandleAsync(new GetRetirementRequestsQuery(status, reason, warehouseId, from, to, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Lending.View, InventoryPermissions.Retirement.Request);

        requests.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetRetirementRequestQuery, RetirementDetail> handler, CancellationToken ct) =>
        {
            Result<RetirementDetail> result = await handler.HandleAsync(new GetRetirementRequestQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Lending.View, InventoryPermissions.Retirement.Request);

        requests.MapPost("/", async (CreateRetirementRequestCommand command, ICommandHandler<CreateRetirementRequestCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/retirement-requests/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Retirement.Request);

        requests.MapPut("/{id:guid}/approve", async (Guid id, DecisionRequest? request, ICommandHandler<DecideRetirementCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new DecideRetirementCommand(id, true, request?.Note, request?.DisposalMethod), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Retirement.Approve);

        requests.MapPut("/{id:guid}/reject", async (Guid id, DecisionRequest request, ICommandHandler<DecideRetirementCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new DecideRetirementCommand(id, false, request.Note, null), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Retirement.Approve);

        requests.MapPut("/{id:guid}/cancel", async (Guid id, ICommandHandler<CancelRetirementCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelRetirementCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Retirement.Request);

        requests.MapPost("/{id:guid}/attachments", async (
            Guid id, IFormFile file, IOptions<FileStorageOptions> fileOptions, ICommandHandler<UploadLendingAttachmentCommand, Guid> handler, CancellationToken ct,
            string? kind = null) =>
        {
            byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), fileOptions.Value.MaxUploadBytes, ct);
            if (content is null)
            {
                return Results.Problem(statusCode: 413, title: "File.TooLarge", detail: "حجم الملف أكبر من المسموح.");
            }

            Result<Guid> result = await handler.HandleAsync(new UploadLendingAttachmentCommand("RetirementRequest", id, kind ?? "Photo", content, file.FileName), ct);
            return result.Match(fileId => Results.Ok(new { id = fileId }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Retirement.Request).DisableAntiforgery();
    }

    private static void MapAttachments(RouteGroupBuilder attachments) =>
        attachments.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetLendingAttachmentFileQuery, LendingFileRef> handler, CancellationToken ct) =>
        {
            Result<LendingFileRef> result = await handler.HandleAsync(new GetLendingAttachmentFileQuery(id), ct);
            return result.IsFailure ? result.ToProblem() : Results.File(result.Value!.FullPath, result.Value.ContentType, result.Value.FileName);
        }).RequireAnyPermission(InventoryPermissions.Lending.View, InventoryPermissions.Retirement.Request);

    private static void MapUnits(RouteGroupBuilder units)
    {
        units.MapGet("/", async (
            IQueryHandler<GetLendableUnitsQuery, IReadOnlyList<LendableUnitSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? productId = null, string? status = null, string? condition = null, Guid? warehouseId = null, Guid? supplierId = null,
            string? search = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<LendableUnitSummary>> result = await handler.HandleAsync(
                new GetLendableUnitsQuery(productId, status, condition, warehouseId, supplierId, search, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        units.MapGet("/facets", async (
            IQueryHandler<GetLendableUnitFacetsQuery, UnitFacets> handler, CancellationToken ct,
            Guid? productId = null, string? status = null, string? condition = null, Guid? warehouseId = null, Guid? supplierId = null,
            string? search = null) =>
        {
            Result<UnitFacets> result = await handler.HandleAsync(
                new GetLendableUnitFacetsQuery(productId, status, condition, warehouseId, supplierId, search), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        units.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetLendableUnitQuery, LendableUnitDetail> handler, CancellationToken ct) =>
        {
            Result<LendableUnitDetail> result = await handler.HandleAsync(new GetLendableUnitQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        units.MapGet("/{id:guid}/history", async (
            Guid id, IQueryHandler<GetLendableUnitHistoryQuery, IReadOnlyList<UnitEventItem>> handler, HttpContext http, CancellationToken ct,
            int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<UnitEventItem>> result = await handler.HandleAsync(new GetLendableUnitHistoryQuery(id, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        units.MapPost("/register", async (
            RegisterLendableUnitsCommand command, ICommandHandler<RegisterLendableUnitsCommand, IReadOnlyList<Guid>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<Guid>> result = await handler.HandleAsync(command, ct);
            return result.Match(ids => Results.Ok(new { ids }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage);

        units.MapPut("/{id:guid}/maintenance", async (
            Guid id, MaintenanceRequest request, ICommandHandler<SetUnitMaintenanceCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetUnitMaintenanceCommand(id, request.UnderMaintenance, request.Note), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage);

        // LR-FIX-1 «عُثر عليه»: a device retired as lost comes back to a warehouse (stock +1).
        units.MapPost("/{id:guid}/found", async (
            Guid id, MarkLendableUnitFoundRequest request, ICommandHandler<MarkLendableUnitFoundCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new MarkLendableUnitFoundCommand(id, request.WarehouseId, request.Condition, request.Note), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Retirement.Approve);

        units.MapPut("/{id:guid}/condition", async (
            Guid id, ConditionRequest request, ICommandHandler<ChangeUnitConditionCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ChangeUnitConditionCommand(id, request.Condition, request.Note), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.Manage);
    }

    private sealed record UpdateLendingRequest(
        Guid? BeneficiaryId, Guid? NeedLineId, string Purpose, string PeriodType, DateOnly? LentOn, DateOnly? ExpectedReturnDate, string ReceiverName,
        string? ReceiverNationalId, string? ReceiverPhone, string? Notes);

    private sealed record AddItemRequest(Guid UnitId, string? Notes);

    private sealed record ReasonRequest(string Reason);

    private sealed record HandOverRequest(DateOnly? LentOn);

    private sealed record PeriodRequest(string ChangeType, DateOnly? NewDate, string Reason);

    private sealed record ReturnRequest(DateOnly ReturnedOn, string ReturnedByName, Guid WarehouseId, string? Notes, IReadOnlyList<ReturnLineInput> Lines);

    private sealed record DecisionRequest(string? Note, string? DisposalMethod);

    private sealed record MaintenanceRequest(bool UnderMaintenance, string Note);

    private sealed record ConditionRequest(string Condition, string Note);

    /// <summary>INV3: the lending item page (plan §2b) and the D18 reconciliation check.</summary>
    private static void MapItemPage(IEndpointRouteBuilder app)
    {
        // INV3 (plan §2b, P4 step 7): the lending item page.
        RouteGroupBuilder item = app.MapGroup("/api/inventory/items/{itemId:guid}/lending").WithTags("Inventory.Lending");
        item.MapGet("/overview", async (Guid itemId, IQueryHandler<GetLendingItemOverviewQuery, LendingItemOverview> handler, CancellationToken ct) =>
        {
            Result<LendingItemOverview> result = await handler.HandleAsync(new GetLendingItemOverviewQuery(itemId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        item.MapGet("/units", async (
            Guid itemId, IQueryHandler<GetLendableUnitsQuery, IReadOnlyList<LendableUnitSummary>> handler, HttpContext http, CancellationToken ct,
            string? status = null, string? condition = null, Guid? warehouseId = null, Guid? supplierId = null, string? search = null,
            int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<LendableUnitSummary>> result = await handler.HandleAsync(
                new GetLendableUnitsQuery(itemId, status, condition, warehouseId, supplierId, search, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        item.MapGet("/lendings", async (
            Guid itemId, IQueryHandler<GetLendingsQuery, IReadOnlyList<LendingSummary>> handler, HttpContext http, CancellationToken ct,
            string? status = null, string? due = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<LendingSummary>> result = await handler.HandleAsync(
                new GetLendingsQuery(status, null, due, null, null, null, itemId, from, to, null, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        item.MapGet("/events", async (
            Guid itemId, IQueryHandler<GetLendingItemEventsQuery, IReadOnlyList<LendingItemEvent>> handler, HttpContext http, CancellationToken ct,
            int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<LendingItemEvent>> result = await handler.HandleAsync(new GetLendingItemEventsQuery(itemId, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        item.MapGet("/history", async (
            Guid itemId, IQueryHandler<GetProductLendingHistoryQuery, IReadOnlyList<ProductLendingHistoryRow>> handler, HttpContext http, CancellationToken ct,
            DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<ProductLendingHistoryRow>> result = await handler.HandleAsync(new GetProductLendingHistoryQuery(itemId, from, to, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Lending.View);

        // D18 (plan P4 step 10): the hidden admin reconciliation check - empty when every lending item's balance equals its
        // in-warehouse units.
        app.MapGet("/api/inventory/lending/reconcile", async (IQueryHandler<GetLendingReconcileQuery, IReadOnlyList<LendingReconcileRow>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<LendingReconcileRow>> result = await handler.HandleAsync(new GetLendingReconcileQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Stock.ViewAllWarehouses).WithTags("Inventory.Lending");
    }
}
