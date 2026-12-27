using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;
using SharedKernel;

namespace Beneficiaries.Infrastructure.Endpoints;

/// <summary>SPN (the sponsorship engine) - setup, lookups, needs and sponsorships under <c>/api/spn</c>.
/// <list type="bullet">
/// <item>Setup: <c>duration-types</c>, <c>settings</c> (Sponsorships.Settings to change, View to read).</item>
/// <item>Lookups: <c>lookups/{sponsors|items|warehouses|inventory-rate}</c> (View).</item>
/// <item>Needs: list / get / pending (View); create, edit, «تفعيل» (submit), return to draft, end, propose / apply /
/// withdraw a cost (Manage). APPROVALS-REMOVED: approve and decide answer 410.</item>
/// <item>Sponsorships: list / get (View); every write (Manage) - create, edit, activate|suspend|resume, close, members,
/// amounts, assignments.</item>
/// </list></summary>
internal sealed class SpnEndpoints : IEndpoint
{
    private const string View = BeneficiariesPermissions.Sponsorships.View;
    private const string Manage = BeneficiariesPermissions.Sponsorships.Manage;
    private const string Settings = BeneficiariesPermissions.Sponsorships.Settings;
    private const string SupplierView = Suppliers.Contracts.SuppliersPermissions.Suppliers.View;

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder spn = app.MapGroup("/api/spn").WithTags("Sponsorships");
        MapSetup(spn);
        MapLookups(spn);
        MapSponsors(spn);
        MapNeeds(spn);
        MapSponsorships(spn);
        MapPayments(spn);
        MapOrders(spn);
        MapReports(spn);
    }

    private static IResult Ok<T>(Result<T> result) => result.Match(v => Results.Ok(v), r => r.ToProblem());

    private static IResult NoContent(Result result) => result.Match(Results.NoContent, r => r.ToProblem());

    private static IResult Created(Result<Guid> result, string path) =>
        result.Match(id => Results.Created($"{path}/{id}", new { id }), r => r.ToProblem());

    private static void MapSetup(RouteGroupBuilder spn)
    {
        spn.MapGet("/duration-types", async (IQueryHandler<GetSpnDurationTypesQuery, IReadOnlyList<SpnDurationTypeItem>> h, CancellationToken ct,
            bool includeInactive = false) => Ok(await h.HandleAsync(new GetSpnDurationTypesQuery(includeInactive), ct)))
            .RequirePermission(View);

        spn.MapPost("/duration-types", async (SpnDurationTypeRequest r, ICommandHandler<CreateSpnDurationTypeCommand, Guid> h, CancellationToken ct) =>
            Created(await h.HandleAsync(new CreateSpnDurationTypeCommand(r.NameAr, r.Unit, r.Every, r.SortOrder), ct), "/api/spn/duration-types"))
            .RequirePermission(Settings);

        spn.MapPut("/duration-types/{id:guid}", async (Guid id, SpnDurationTypeRequest r, ICommandHandler<UpdateSpnDurationTypeCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new UpdateSpnDurationTypeCommand(id, r.NameAr, r.Unit, r.Every, r.SortOrder, r.IsActive), ct)))
            .RequirePermission(Settings);

        spn.MapGet("/settings", async (IQueryHandler<GetSpnSettingsQuery, SpnSettings> h, CancellationToken ct) =>
            Ok(await h.HandleAsync(new GetSpnSettingsQuery(), ct)))
            .RequirePermission(View);

        spn.MapPut("/settings", async (UpdateSpnSettingsCommand r, ICommandHandler<UpdateSpnSettingsCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(r, ct)))
            .RequirePermission(Settings);
    }

    // The sponsors list (the sponsors page): every non-Vendor supplier, money for the current month only with Sponsorships.View.
    private static void MapSponsors(RouteGroupBuilder spn)
    {
        spn.MapGet("/sponsors", async (IQueryHandler<GetSpnSponsorListQuery, IReadOnlyList<SpnSponsorListItem>> h, HttpContext http, CancellationToken ct,
            string? search = null, string? types = null, string? active = null, string? money = null, string? kitchen = null,
            Guid? fundId = null, int? page = null, int? pageSize = null) =>
            (await h.HandleAsync(new GetSpnSponsorListQuery(search, List(types), List(active), List(money), List(kitchen), fundId, page, pageSize), ct))
                .Match(list => ListResults.Ok(list, http), r => r.ToProblem()))
            .RequireAnyPermission(SupplierView, View);

        spn.MapGet("/sponsors/facets", async (IQueryHandler<GetSpnSponsorFacetsQuery, SpnSponsorFacets> h, CancellationToken ct,
            string? search = null, string? types = null, string? active = null, string? money = null, string? kitchen = null, Guid? fundId = null) =>
            Ok(await h.HandleAsync(new GetSpnSponsorFacetsQuery(
                new GetSpnSponsorListQuery(search, List(types), List(active), List(money), List(kitchen), fundId, null, null)), ct)))
            .RequireAnyPermission(SupplierView, View);

        spn.MapGet("/sponsors/{supplierId:guid}", async (Guid supplierId, IQueryHandler<GetSpnSponsorQuery, SpnSponsorListItem> h, CancellationToken ct) =>
            Ok(await h.HandleAsync(new GetSpnSponsorQuery(supplierId), ct)))
            .RequireAnyPermission(SupplierView, View);
    }

    private static IReadOnlyList<string>? List(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void MapLookups(RouteGroupBuilder spn)
    {
        RouteGroupBuilder lookups = spn.MapGroup("/lookups");
        // association_docs#221: a program has a pocket of its own, so nobody picks its fund.
        lookups.Map("/funds", () => Results.Problem(
                statusCode: StatusCodes.Status410Gone, title: "Spn.RouteGone", detail: "هذا المسار أُزيل. لكل برنامج جيبه.",
                extensions: new Dictionary<string, object?> { ["replacedBy"] = "GET /api/spn/sponsorships/{id}" }))
            .RequireAuthorization()
            .ExcludeFromDescription();

        lookups.MapGet("/sponsors", async (IQueryHandler<GetSpnSponsorsQuery, IReadOnlyList<SpnSponsorItem>> h, CancellationToken ct,
            string? search = null, Guid[]? ids = null, bool activeOnly = true) =>
            Ok(await h.HandleAsync(new GetSpnSponsorsQuery(search, ids, activeOnly), ct)))
            .RequirePermission(View);

        lookups.MapGet("/items", async (IQueryHandler<GetSpnItemsQuery, IReadOnlyList<SpnItemRef>> h, CancellationToken ct,
            string? search = null, Guid[]? ids = null) =>
            Ok(await h.HandleAsync(new GetSpnItemsQuery(search, ids), ct)))
            .RequirePermission(View);

        lookups.MapGet("/warehouses", async (IQueryHandler<GetSpnWarehousesQuery, IReadOnlyList<SpnWarehouseItem>> h, CancellationToken ct) =>
            Ok(await h.HandleAsync(new GetSpnWarehousesQuery(), ct)))
            .RequirePermission(View);

        lookups.MapGet("/inventory-rate", async (Guid itemId, Guid warehouseId, IQueryHandler<GetSpnInventoryRateQuery, SpnInventoryRate> h, CancellationToken ct) =>
            Ok(await h.HandleAsync(new GetSpnInventoryRateQuery(itemId, warehouseId), ct)))
            .RequirePermission(View);
    }

    private static void MapNeeds(RouteGroupBuilder spn)
    {
        spn.MapGet("/needs", async (HttpContext http, IQueryHandler<GetSpnNeedsQuery, IReadOnlyList<SpnNeedSummary>> h, CancellationToken ct,
            Guid? familyId = null, string? status = null, Guid? sponsorshipId = null, bool? unassigned = null, string? nature = null,
            string? search = null, int? page = null, int? pageSize = null, Guid? supplierId = null) =>
        {
            Result<IReadOnlyList<SpnNeedSummary>> result = await h.HandleAsync(
                new GetSpnNeedsQuery(familyId, status, sponsorshipId, unassigned, nature, search, page, pageSize, supplierId), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(View);

        spn.MapGet("/needs/pending", async (IQueryHandler<GetSpnPendingQuery, IReadOnlyList<SpnPendingItem>> h, CancellationToken ct) =>
            Ok(await h.HandleAsync(new GetSpnPendingQuery(), ct)))
            .RequirePermission(View);

        spn.MapGet("/needs/{id:guid}", async (Guid id, IQueryHandler<GetSpnNeedQuery, SpnNeedDetail> h, CancellationToken ct) =>
            Ok(await h.HandleAsync(new GetSpnNeedQuery(id), ct)))
            .RequirePermission(View);

        spn.MapPost("/families/{familyId:guid}/needs", async (Guid familyId, SpnNeedRequest r, ICommandHandler<CreateSpnNeedCommand, Guid> h, CancellationToken ct) =>
            Created(await h.HandleAsync(new CreateSpnNeedCommand(familyId, r.Need, r.Cost, r.CashAlternative), ct), "/api/spn/needs"))
            .RequirePermission(Manage);

        // SPN-R: a need whose recipient is a sponsor (an association the org supports) - donors only, never a vendor.
        spn.MapPost("/sponsors/{supplierId:guid}/needs", async (Guid supplierId, SpnNeedRequest r, ICommandHandler<CreateSpnNeedCommand, Guid> h, CancellationToken ct) =>
            Created(await h.HandleAsync(new CreateSpnNeedCommand(null, r.Need, r.Cost, r.CashAlternative, supplierId), ct), "/api/spn/needs"))
            .RequirePermission(Manage);

        spn.MapPut("/needs/{id:guid}", async (Guid id, SpnNeedRequest r, ICommandHandler<UpdateSpnNeedCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new UpdateSpnNeedCommand(id, r.Need, r.Cost, r.CashAlternative), ct)))
            .RequirePermission(Manage);

        spn.MapPost("/needs/{id:guid}/submit", async (Guid id, ICommandHandler<SubmitSpnNeedCommand, string> h, CancellationToken ct) =>
            (await h.HandleAsync(new SubmitSpnNeedCommand(id), ct)).Match(status => Results.Ok(new { status }), r => r.ToProblem()))
            .RequirePermission(Manage);

        ApprovalGone.Map(spn, "/needs/{id:guid}/approve", "POST /api/spn/needs/{id}/submit");

        spn.MapPost("/needs/{id:guid}/return", async (Guid id, SpnReasonRequest r, ICommandHandler<ReturnSpnNeedCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new ReturnSpnNeedCommand(id, r.Reason), ct)))
            .RequirePermission(Manage);

        spn.MapPost("/needs/{id:guid}/end", async (Guid id, SpnEndRequest r, ICommandHandler<EndSpnNeedCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new EndSpnNeedCommand(id, r.On, r.Reason), ct)))
            .RequirePermission(Manage);

        spn.MapPost("/needs/{id:guid}/costs", async (Guid id, SpnProposeCostRequest r, ICommandHandler<ProposeSpnCostCommand, Guid> h, CancellationToken ct) =>
            Created(await h.HandleAsync(new ProposeSpnCostCommand(id, r.Kind, r.Cost, r.EffectiveFrom, r.Reason), ct), "/api/spn/costs"))
            .RequirePermission(Manage);

        spn.MapPost("/costs/{id:guid}/apply", async (Guid id, ICommandHandler<DecideSpnCostCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new DecideSpnCostCommand(id, true, null), ct)))
            .RequirePermission(Manage);

        spn.MapPost("/costs/{id:guid}/withdraw", async (Guid id, SpnReasonRequest r, ICommandHandler<DecideSpnCostCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new DecideSpnCostCommand(id, false, r.Reason), ct)))
            .RequirePermission(Manage);

        ApprovalGone.Map(spn, "/costs/{id:guid}/decide", "POST /api/spn/costs/{id}/apply");
    }

    private static void MapSponsorships(RouteGroupBuilder spn)
    {
        spn.MapGet("/sponsorships", async (HttpContext http, IQueryHandler<GetSpnSponsorshipsQuery, IReadOnlyList<SpnSponsorshipSummary>> h, CancellationToken ct,
            string? type = null, string? status = null, Guid? fundId = null, Guid? supplierId = null, Guid? familyId = null,
            string? search = null, int? page = null, int? pageSize = null, Guid? recipientSupplierId = null) =>
        {
            Result<IReadOnlyList<SpnSponsorshipSummary>> result = await h.HandleAsync(
                new GetSpnSponsorshipsQuery(type, status, fundId, supplierId, familyId, search, page, pageSize, recipientSupplierId), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(View);

        spn.MapGet("/sponsorships/{id:guid}", async (Guid id, IQueryHandler<GetSpnSponsorshipQuery, SpnSponsorshipDetail> h, CancellationToken ct) =>
            Ok(await h.HandleAsync(new GetSpnSponsorshipQuery(id), ct)))
            .RequirePermission(View);

        spn.MapPost("/sponsorships", async (SpnSponsorshipRequest r, ICommandHandler<CreateSpnSponsorshipCommand, Guid> h, CancellationToken ct) =>
            Created(await h.HandleAsync(new CreateSpnSponsorshipCommand(r.Type, r.Sponsorship, r.Sponsor), ct), "/api/spn/sponsorships"))
            .RequirePermission(Manage);

        spn.MapPut("/sponsorships/{id:guid}", async (Guid id, SpnSponsorshipUpdateRequest r, ICommandHandler<UpdateSpnSponsorshipCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new UpdateSpnSponsorshipCommand(id, r.NameAr, r.TargetFamilies, r.StartDate, r.EndDate, r.Notes), ct)))
            .RequirePermission(Manage);

        foreach (string action in new[] { "activate", "suspend", "resume" })
        {
            spn.MapPost($"/sponsorships/{{id:guid}}/{action}", async (Guid id, ICommandHandler<ChangeSpnSponsorshipCommand> h, CancellationToken ct) =>
                NoContent(await h.HandleAsync(new ChangeSpnSponsorshipCommand(id, action), ct)))
                .RequirePermission(Manage);
        }

        spn.MapPost("/sponsorships/{id:guid}/close", async (Guid id, SpnCloseRequest r, ICommandHandler<CloseSpnSponsorshipCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new CloseSpnSponsorshipCommand(id, r.On, r.Reason, r.ToFundId), ct)))
            .RequirePermission(Manage);

        spn.MapGet("/sponsorships/{id:guid}/close-check", async (Guid id, IQueryHandler<GetSpnCloseCheckQuery, SpnCloseCheck> h, CancellationToken ct) =>
            Ok(await h.HandleAsync(new GetSpnCloseCheckQuery(id), ct)))
            .RequirePermission(Manage);

        spn.MapPost("/sponsorships/{id:guid}/members", async (Guid id, SpnMemberInput r, ICommandHandler<AddSpnMemberCommand, Guid> h, CancellationToken ct) =>
            Created(await h.HandleAsync(new AddSpnMemberCommand(id, r), ct), "/api/spn/members"))
            .RequirePermission(Manage);

        spn.MapPut("/members/{id:guid}", async (Guid id, SpnMemberUpdateRequest r, ICommandHandler<UpdateSpnMemberCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new UpdateSpnMemberCommand(id, r.PaysIn, r.EndDate, r.Notes), ct)))
            .RequirePermission(Manage);

        spn.MapPost("/members/{id:guid}/end", async (Guid id, SpnEndRequest r, ICommandHandler<EndSpnMemberCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new EndSpnMemberCommand(id, r.On, r.Reason), ct)))
            .RequirePermission(Manage);

        spn.MapPost("/members/{id:guid}/amounts", async (Guid id, SpnMemberAmountRequest r, ICommandHandler<SetSpnMemberAmountCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new SetSpnMemberAmountCommand(id, r.Amount, r.EffectiveFrom, r.Reason), ct)))
            .RequirePermission(Manage);

        spn.MapPost("/sponsorships/{id:guid}/assignments", async (Guid id, SpnAssignRequest r, ICommandHandler<AssignSpnNeedCommand, Guid> h, CancellationToken ct) =>
            Created(await h.HandleAsync(new AssignSpnNeedCommand(id, r.NeedId, r.MemberId, r.FromDate), ct), "/api/spn/assignments"))
            .RequirePermission(Manage);

        spn.MapPut("/assignments/{id:guid}", async (Guid id, SpnReassignRequest r, ICommandHandler<ReassignSpnNeedCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new ReassignSpnNeedCommand(id, r.MemberId), ct)))
            .RequirePermission(Manage);

        spn.MapPost("/assignments/{id:guid}/end", async (Guid id, SpnEndRequest r, ICommandHandler<EndSpnAssignmentCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new EndSpnAssignmentCommand(id, r.On, r.Reason), ct)))
            .RequirePermission(Manage);
    }

    private static void MapPayments(RouteGroupBuilder spn)
    {
        const string record = BeneficiariesPermissions.SponsorPayments.Record;

        spn.MapPost("/sponsorships/{id:guid}/payments", async (Guid id, SpnPaymentRequest r, ICommandHandler<RecordSpnPaymentCommand, Guid> h,
            CancellationToken ct) =>
            Created(await h.HandleAsync(new RecordSpnPaymentCommand(id, r.MemberId, r.Amount, r.PaidOn, r.Reference, r.Notes), ct), "/api/spn/payments"))
            .RequirePermission(record);

        // APPROVALS-REMOVED: a payment is confirmed in one action by whoever records payments.
        spn.MapPost("/payments/{id:guid}/confirm", async (
                Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] SpnPostRequest? r,
                ICommandHandler<DecideSpnPaymentCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new DecideSpnPaymentCommand(id, true, null) { AccountId = r?.AccountId }, ct)))
            .RequirePermission(record);

        ApprovalGone.Map(spn, "/payments/{id:guid}/decide", "POST /api/spn/payments/{id}/confirm");

        // PTY decision 14: may the caller post the income at once, and to which accounts.
        spn.MapGet("/payments/{id:guid}/post-options", async (
                Guid id, IQueryHandler<GetSpnPaymentPostOptionsQuery, SpnPostOptions> h, CancellationToken ct) =>
            Ok(await h.HandleAsync(new GetSpnPaymentPostOptionsQuery(id), ct)))
            .RequirePermission(record);

        spn.MapPost("/payments/{id:guid}/cancel", async (Guid id, SpnReasonRequest r, ICommandHandler<CancelSpnPaymentCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new CancelSpnPaymentCommand(id, r.Reason), ct)))
            .RequirePermission(record);

        spn.MapGet("/payments", async (HttpContext http, IQueryHandler<GetSpnPaymentsQuery, IReadOnlyList<SpnPaymentItem>> h, CancellationToken ct,
            Guid? sponsorshipId = null, Guid? memberId = null, Guid? supplierId = null, Guid? fundId = null, string? status = null,
            DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<SpnPaymentItem>> result = await h.HandleAsync(
                new GetSpnPaymentsQuery(sponsorshipId, memberId, supplierId, fundId, status, from, to, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(View);

        spn.MapGet("/sponsorships/{id:guid}/money", async (Guid id, IQueryHandler<GetSpnSponsorshipMoneyQuery, SpnSponsorshipMoney> h, CancellationToken ct) =>
            Ok(await h.HandleAsync(new GetSpnSponsorshipMoneyQuery(id), ct)))
            .RequirePermission(View);

        spn.MapGet("/funds/{id:guid}/money", async (Guid id, IQueryHandler<GetSpnFundMoneyQuery, SpnFundMoney> h, CancellationToken ct) =>
            Ok(await h.HandleAsync(new GetSpnFundMoneyQuery(id), ct)))
            .RequirePermission(View);

        spn.MapGet("/members/{id:guid}/statement", async (Guid id, IQueryHandler<GetSpnMemberStatementQuery, SpnMemberStatement> h, CancellationToken ct,
            DateOnly? from = null, DateOnly? to = null) =>
            Ok(await h.HandleAsync(new GetSpnMemberStatementQuery(id, from, to), ct)))
            .RequirePermission(View);
    }

    private static void MapOrders(RouteGroupBuilder spn)
    {
        const string prepare = BeneficiariesPermissions.SponsorOrders.Prepare;

        spn.MapGet("/due", async (IQueryHandler<GetSpnDueQuery, SpnDueList> h, CancellationToken ct, Guid? sponsorshipId = null, Guid? fundId = null,
            DateOnly? from = null, DateOnly? to = null, string? kind = null) =>
            Ok(await h.HandleAsync(new GetSpnDueQuery(sponsorshipId, fundId, from, to, kind), ct)))
            .RequirePermission(View);

        spn.MapPost("/orders", async (CreateSpnOrderCommand command, ICommandHandler<CreateSpnOrderCommand, Guid> h, CancellationToken ct) =>
            Created(await h.HandleAsync(command, ct), "/api/spn/orders"))
            .RequirePermission(prepare);

        ApprovalGone.Map(spn, "/orders/{id:guid}/approve", "POST /api/spn/orders/{id}/execute");

        // The execute window: the total, and the accounts it may be paid from.
        spn.MapGet("/orders/{id:guid}/execute-check", async (
                Guid id, IQueryHandler<GetSpnOrderExecuteCheckQuery, SpnExecuteCheck> h, CancellationToken ct) =>
            Ok(await h.HandleAsync(new GetSpnOrderExecuteCheckQuery(id), ct)))
            .RequirePermission(prepare);

        spn.MapPost("/orders/{id:guid}/execute", async (
                Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] SpnExecuteRequest? r,
                ICommandHandler<ExecuteSpnOrderCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new ExecuteSpnOrderCommand(id, r?.AccountId, r?.Consent), ct)))
            .RequirePermission(prepare);

        spn.MapPost("/orders/{id:guid}/cancel", async (Guid id, SpnReasonRequest r, ICommandHandler<CancelSpnOrderCommand> h, CancellationToken ct) =>
            NoContent(await h.HandleAsync(new CancelSpnOrderCommand(id, r.Reason), ct)))
            .RequirePermission(prepare);

        // multipart: delivered (true|false), note, file (the proof - required when delivered).
        spn.MapPost("/orders/{id:guid}/lines/{lineId:guid}/confirm", async (
            Guid id, Guid lineId, HttpRequest request, ICommandHandler<ConfirmSpnOrderLineCommand> h, CancellationToken ct) =>
        {
            IFormCollection form = await request.ReadFormAsync(ct);
            bool delivered = bool.TryParse(form["delivered"].ToString(), out bool d) && d;
            string? note = form["note"].ToString() is { Length: > 0 } n ? n : null;
            IFormFile? file = form.Files.GetFile("file");
            byte[]? content = file is null ? null : await BoundedStreamReader.ReadAsync(file.OpenReadStream(), 10L * 1024 * 1024, ct);
            return NoContent(await h.HandleAsync(new ConfirmSpnOrderLineCommand(id, lineId, delivered, note, content, file?.FileName), ct));
        }).RequirePermission(prepare).DisableAntiforgery();

        spn.MapGet("/orders/{id:guid}/lines/{lineId:guid}/proof", async (
            Guid id, Guid lineId, IQueryHandler<GetSpnOrderLineProofQuery, SpnProofFile> h, CancellationToken ct) =>
            (await h.HandleAsync(new GetSpnOrderLineProofQuery(id, lineId), ct)).Match(f => Results.File(f.FullPath, f.ContentType, f.FileName), r => r.ToProblem()))
            .RequirePermission(View);

        spn.MapGet("/orders", async (HttpContext http, IQueryHandler<GetSpnOrdersQuery, IReadOnlyList<SpnOrderSummary>> h, CancellationToken ct,
            Guid? sponsorshipId = null, Guid? fundId = null, string? status = null, string? kind = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<SpnOrderSummary>> result = await h.HandleAsync(new GetSpnOrdersQuery(sponsorshipId, fundId, status, kind, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(View);

        spn.MapGet("/orders/{id:guid}", async (Guid id, IQueryHandler<GetSpnOrderQuery, SpnOrderDetail> h, CancellationToken ct) =>
            Ok(await h.HandleAsync(new GetSpnOrderQuery(id), ct)))
            .RequirePermission(View);

        // association_docs#138: does the fund cover the order's total? It takes no amount from the request (see NeedEndpoints).
        spn.MapGet("/orders/{id:guid}/fund-check", async (Guid id, IQueryHandler<GetSpnOrderFundCheckQuery, RecordFundCheck?> h, CancellationToken ct) =>
            (await h.HandleAsync(new GetSpnOrderFundCheckQuery(id), ct))
                .Match(check => check is null ? Results.NoContent() : Results.Ok(check), r => r.ToProblem()))
            .RequirePermission(View);
    }
    /// <summary>Phase 6: the dashboard and the reports. Each report answers JSON, or a file with <c>?format=csv|xlsx|pdf|docx</c>
    /// (the file needs Sponsorships.Export, checked by the export handler before any read).</summary>
    private static void MapReports(RouteGroupBuilder spn)
    {
        spn.MapGet("/dashboard", async (IQueryHandler<GetSpnDashboardQuery, SpnDashboard> h, IQueryHandler<ExportSpnReportQuery, SpnExportFile> export,
            HttpContext http, CancellationToken ct, string? filter = null, int? days = null, Guid? fundId = null, string? format = null) =>
            await Report(http, h, export, new GetSpnDashboardQuery(filter, days, fundId), format, ct))
            .RequirePermission(View);

        spn.MapGet("/reports/sponsorships/{id:guid}", async (Guid id, IQueryHandler<GetSpnSponsorshipReportQuery, SpnSponsorshipReport> h,
            IQueryHandler<ExportSpnReportQuery, SpnExportFile> export, HttpContext http, CancellationToken ct,
            DateOnly? from = null, DateOnly? to = null, string? format = null) =>
            await Report(http, h, export, new GetSpnSponsorshipReportQuery(id, from, to), format, ct))
            .RequirePermission(View);

        spn.MapGet("/reports/sponsors/{supplierId:guid}", async (Guid supplierId, IQueryHandler<GetSpnSponsorReportQuery, SpnSponsorReport> h,
            IQueryHandler<ExportSpnReportQuery, SpnExportFile> export, HttpContext http, CancellationToken ct,
            DateOnly? from = null, DateOnly? to = null, bool hideNames = false, string? format = null) =>
            await Report(http, h, export, new GetSpnSponsorReportQuery(supplierId, from, to, hideNames), format, ct))
            .RequirePermission(View);

        spn.MapGet("/reports/families/{familyId:guid}", async (Guid familyId, IQueryHandler<GetSpnFamilyReportQuery, SpnFamilyReport> h,
            IQueryHandler<ExportSpnReportQuery, SpnExportFile> export, HttpContext http, CancellationToken ct,
            DateOnly? from = null, DateOnly? to = null, string? format = null) =>
            await Report(http, h, export, new GetSpnFamilyReportQuery(familyId, from, to), format, ct))
            .RequirePermission(View);

        spn.MapGet("/reports/overall", async (IQueryHandler<GetSpnOverallReportQuery, SpnOverallReport> h,
            IQueryHandler<ExportSpnReportQuery, SpnExportFile> export, HttpContext http, CancellationToken ct,
            DateOnly? from = null, DateOnly? to = null, Guid? fundId = null, int? months = null, string? format = null) =>
            await Report(http, h, export, new GetSpnOverallReportQuery(from, to, fundId, months), format, ct))
            .RequirePermission(View);

        // familyIds: a comma list (beneficiaries=selected).
        spn.MapGet("/sponsor-statement", async (IQueryHandler<GetSpnSponsorStatementQuery, SpnSponsorStatement> h,
            IQueryHandler<ExportSpnReportQuery, SpnExportFile> export, HttpContext http, CancellationToken ct,
            Guid? memberId = null, Guid? sponsorshipId = null, string? beneficiaries = null, string? familyIds = null,
            DateOnly? from = null, DateOnly? to = null, bool hideNames = false, string? format = null) =>
        {
            List<Guid> ids = [];
            foreach (string part in (familyIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!Guid.TryParse(part, out Guid g))
                {
                    return Results.Problem(statusCode: 400, title: "Spn.FamilyIdsInvalid", detail: "قائمة الأسر غير صحيحة.");
                }

                ids.Add(g);
            }

            return await Report(http, h, export,
                new GetSpnSponsorStatementQuery(memberId, sponsorshipId, beneficiaries, ids.Count == 0 ? null : ids, from, to, hideNames), format, ct);
        }).RequirePermission(View);
    }

    private static async Task<IResult> Report<TQuery, TReport>(
        HttpContext http, IQueryHandler<TQuery, TReport> handler, IQueryHandler<ExportSpnReportQuery, SpnExportFile> export, TQuery query,
        string? format, CancellationToken ct)
        where TQuery : IQuery<TReport>
    {
        if (string.IsNullOrWhiteSpace(format))
        {
            return Ok(await handler.HandleAsync(query, ct));
        }

        Result<SpnExportFile> file = await export.HandleAsync(new ExportSpnReportQuery(query!, format), ct);
        if (file.IsFailure)
        {
            return file.ToProblem();
        }

        var disposition = new ContentDispositionHeaderValue("attachment");
        disposition.SetHttpFileName(file.Value!.FileName);
        http.Response.Headers.ContentDisposition = disposition.ToString();
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.Pragma = "no-cache";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(file.Value.Content, file.Value.ContentType);
    }
}
