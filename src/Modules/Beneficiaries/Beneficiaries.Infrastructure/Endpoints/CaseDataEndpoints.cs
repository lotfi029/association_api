using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Beneficiaries.Infrastructure.Endpoints;

/// <summary>FC A2 (plan §4): the case-study routes.
/// <list type="bullet">
/// <item>Settings (the lookup permission, <c>Settings.View</c>/<c>Settings.Update</c>): <c>/api/governorates</c>,
/// <c>/api/centers?governorateId=</c>, <c>/api/villages?centerId=</c>, <c>/api/income-types</c>, <c>/api/expense-types</c>,
/// <c>/api/document-types</c> - list, create, update (rename / reorder / deactivate; never delete).</item>
/// <item>Pickers (<c>Inventory.Beneficiaries.View</c>): <c>/api/families/lookups/{kind}?parentId=</c>, active rows only.</item>
/// <item>The family's money, housing and research: <c>GET</c> (View) / <c>PUT</c> (Update) under <c>/api/families/{id}</c>.</item>
/// </list></summary>
internal sealed class CaseDataEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        foreach ((string route, string kind, string parentParam) in new[]
        {
            ("/api/governorates", CaseLookupKinds.Governorates, ""),
            ("/api/centers", CaseLookupKinds.Centers, "governorateId"),
            ("/api/villages", CaseLookupKinds.Villages, "centerId"),
            ("/api/income-types", CaseLookupKinds.IncomeTypes, ""),
            ("/api/expense-types", CaseLookupKinds.ExpenseTypes, ""),
            ("/api/document-types", CaseLookupKinds.DocumentTypes, ""),
        })
        {
            RouteGroupBuilder group = app.MapGroup(route).WithTags("Family settings");
            group.MapGet("/", async (
                IQueryHandler<GetCaseLookupsQuery, IReadOnlyList<CaseLookupItem>> handler, HttpContext http, CancellationToken ct, bool includeInactive = false) =>
            {
                Guid? parent = parentParam.Length > 0 && Guid.TryParse(http.Request.Query[parentParam], out Guid p) ? p : null;
                Result<IReadOnlyList<CaseLookupItem>> result = await handler.HandleAsync(new GetCaseLookupsQuery(kind, parent, includeInactive), ct);
                return result.Match(Results.Ok, r => r.ToProblem());
            }).RequirePermission(BorrowedSettingsPermissions.View);

            group.MapPost("/", async (
                CaseLookupRequest request, ICommandHandler<CreateCaseLookupCommand, Guid> handler, CancellationToken ct) =>
            {
                Result<Guid> result = await handler.HandleAsync(new CreateCaseLookupCommand(kind, request.NameAr, request.SortOrder, request.ParentId, request.Code, request.NeedCategoryId), ct);
                return result.Match(id => Results.Created($"{route}/{id}", new { id }), r => r.ToProblem());
            }).RequirePermission(BorrowedSettingsPermissions.Update);

            group.MapPut("/{id:guid}", async (
                Guid id, CaseLookupRequest request, ICommandHandler<UpdateCaseLookupCommand> handler, CancellationToken ct) =>
            {
                Result result = await handler.HandleAsync(new UpdateCaseLookupCommand(kind, id, request.NameAr, request.SortOrder, request.Code, request.IsActive ?? true, request.NeedCategoryId), ct);
                return result.Match(Results.NoContent, r => r.ToProblem());
            }).RequirePermission(BorrowedSettingsPermissions.Update);
        }

        RouteGroupBuilder families = app.MapGroup("/api/families").WithTags("Families");

        families.MapGet("/lookups/case/{kind}", async (
            string kind, IQueryHandler<GetCaseLookupsQuery, IReadOnlyList<CaseLookupItem>> handler, CancellationToken ct, Guid? parentId = null) =>
        {
            Result<IReadOnlyList<CaseLookupItem>> result = await handler.HandleAsync(new GetCaseLookupsQuery(kind, parentId, false), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapGet("/lookups/places", async (
            IQueryHandler<SearchAddressPlacesQuery, IReadOnlyList<AddressPlace>> handler, CancellationToken ct, string? search = null) =>
        {
            Result<IReadOnlyList<AddressPlace>> result = await handler.HandleAsync(new SearchAddressPlacesQuery(search), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapGet("/{id:guid}/{kind:regex(^(incomes|expenses)$)}", async (
            Guid id, string kind, IQueryHandler<GetFamilyMoneyQuery, FamilyMoneyDto> handler, CancellationToken ct) =>
        {
            Result<FamilyMoneyDto> result = await handler.HandleAsync(new GetFamilyMoneyQuery(id, kind), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapPut("/{id:guid}/{kind:regex(^(incomes|expenses)$)}", async (
            Guid id, string kind, MoneyListRequest request, ICommandHandler<ReplaceFamilyMoneyCommand, FamilyTotals> handler, CancellationToken ct) =>
        {
            Result<FamilyTotals> result = await handler.HandleAsync(new ReplaceFamilyMoneyCommand(id, kind, request.Lines ?? []), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        // D28: «تعليم كمكتمل» / «إعادة فتح» on one expense line.
        families.MapPost("/{id:guid}/expenses/{lineId:guid}/complete", async (
            Guid id, Guid lineId, ICommandHandler<CompleteExpenseLineCommand, FamilyTotals> handler, CancellationToken ct) =>
        {
            Result<FamilyTotals> result = await handler.HandleAsync(new CompleteExpenseLineCommand(id, lineId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        families.MapPost("/{id:guid}/expenses/{lineId:guid}/reopen", async (
            Guid id, Guid lineId, ICommandHandler<ReopenExpenseLineCommand, FamilyTotals> handler, CancellationToken ct) =>
        {
            Result<FamilyTotals> result = await handler.HandleAsync(new ReopenExpenseLineCommand(id, lineId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        families.MapGet("/{id:guid}/housing", async (
            Guid id, IQueryHandler<GetFamilyHousingQuery, HousingDto> handler, CancellationToken ct) =>
        {
            Result<HousingDto> result = await handler.HandleAsync(new GetFamilyHousingQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapPut("/{id:guid}/housing", async (
            Guid id, HousingRequest request, ICommandHandler<UpdateFamilyHousingCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateFamilyHousingCommand(id, request), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        families.MapGet("/{id:guid}/research", async (
            Guid id, IQueryHandler<GetFamilyResearchQuery, ResearchDto> handler, CancellationToken ct) =>
        {
            Result<ResearchDto> result = await handler.HandleAsync(new GetFamilyResearchQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapPut("/{id:guid}/research", async (
            Guid id, ResearchRequest request, ICommandHandler<UpdateFamilyResearchCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateFamilyResearchCommand(id, request), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);
    }
}
