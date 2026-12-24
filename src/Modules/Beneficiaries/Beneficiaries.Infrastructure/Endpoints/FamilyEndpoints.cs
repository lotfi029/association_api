using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Beneficiaries.Infrastructure.Endpoints;

/// <summary>
/// FC A1: the family routes. <c>/api/families</c> is canonical (review F3). FIX-B1: the FAM-era <c>/api/beneficiaries</c> alias
/// (and its FAM JSON shape) is retired - every <c>/api/beneficiaries/*</c> path answers 410 Gone
/// (<see cref="BeneficiariesGoneEndpoints"/>). Permission codes are unchanged (<c>Inventory.Beneficiaries.*</c>).
/// </summary>
internal sealed class FamilyEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder families = app.MapGroup("/api/families").WithTags("Families");

        // RD2 (M3/P7): the list and its facet counts read the query string through ONE binder (comma lists accepted).
        families.MapGet("/", async (IQueryHandler<GetFamiliesQuery, IReadOnlyList<FamilySummary>> handler, HttpContext http, CancellationToken ct) =>
        {
            Result<GetFamiliesQuery> query = FamilyQueryBinder.TryBind(http.Request.Query);
            if (query.IsFailure)
            {
                return query.ToProblem();
            }

            Result<IReadOnlyList<FamilySummary>> result = await handler.HandleAsync(query.Value!, ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapGet("/facets", async (IQueryHandler<GetFamilyFacetsQuery, FamilyFacets> handler, HttpContext http, CancellationToken ct) =>
        {
            Result<GetFamiliesQuery> query = FamilyQueryBinder.TryBind(http.Request.Query);
            if (query.IsFailure)
            {
                return query.ToProblem();
            }

            Result<FamilyFacets> result = await handler.HandleAsync(new GetFamilyFacetsQuery(query.Value!), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetFamilyQuery, FamilySummary> handler, CancellationToken ct) =>
        {
            Result<FamilySummary> result = await handler.HandleAsync(new GetFamilyQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        // FC A1 (ERD rule 1): the family and its head in one request, one transaction.
        families.MapPost("/", async (
            RegisterFamilyRequest request, ICommandHandler<CreateFamilyCommand, Guid> handler, CancellationToken ct) =>
        {
            FamilyInput f = request.Family ?? new FamilyInput(string.Empty, null, null, null, null, [], null, null, null, null);
            Result<Guid> result = await handler.HandleAsync(new CreateFamilyCommand(
                f.NameAr, f.Phone, f.DeclaredHouseholdSize, f.Address, f.Notes, f.CaseTypeIds ?? [], f.PriorityId, f.IncomeStatusId,
                f.MonthlyIncome, f.IncomeSources, request.Head!, request.Beneficiaries,
                f.GovernorateId, f.CenterId, f.VillageId, f.BenefitsFromFoodBank, f.HasRationCard, RequireGovernorate: true), ct);
            return result.Match(id => Results.Created($"/api/families/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Create);

        families.MapGet("/{id:guid}/aid", async (
            Guid id, IQueryHandler<GetFamilyAidQuery, IReadOnlyList<FamilyAidItem>> handler, HttpContext http, CancellationToken ct,
            int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<FamilyAidItem>> result = await handler.HandleAsync(new GetFamilyAidQuery(id, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapPut("/{id:guid}", async (
            Guid id, FamilyInput f, ICommandHandler<UpdateFamilyCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateFamilyCommand(
                id, f.NameAr, f.Phone, f.DeclaredHouseholdSize, f.Address, f.Notes, f.CaseTypeIds ?? [], f.PriorityId,
                f.IncomeStatusId, f.MonthlyIncome, f.IncomeSources, null,
                f.GovernorateId, f.CenterId, f.VillageId, f.BenefitsFromFoodBank, f.HasRationCard), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        families.MapPost("/{id:guid}/status", async (
            Guid id, FamilyStatusRequest request, ICommandHandler<ChangeFamilyStatusCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ChangeFamilyStatusCommand(id, request.Status, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.ChangeStatus);

        foreach (RouteGroupBuilder group in new[] { families })
        {
            group.MapPut("/{id:guid}/active", async (
                Guid id, SetActiveRequest request, ICommandHandler<SetFamilyActiveCommand> handler, CancellationToken ct) =>
            {
                Result result = await handler.HandleAsync(new SetFamilyActiveCommand(id, request.IsActive), ct);
                return result.Match(Results.NoContent, r => r.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.ChangeStatus);

            // BS-A4: the command deletes the rows (inactive + unlinked only); the attachment files go after it committed.
            group.MapDelete("/{id:guid}", async (
                Guid id, IFileStorage fileStorage, ILoggerFactory loggers,
                ICommandHandler<DeleteFamilyCommand, IReadOnlyList<string>> handler, CancellationToken ct) =>
            {
                Result<IReadOnlyList<string>> result = await handler.HandleAsync(new DeleteFamilyCommand(id), ct);
                if (result.IsFailure)
                {
                    return result.ToProblem();
                }

                ILogger logger = loggers.CreateLogger<FamilyEndpoints>();
                foreach (string path in result.Value!)
                {
                    await AttachmentEndpoints.DeleteFileAsync(fileStorage, logger, path);
                }

                return Results.NoContent();
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Delete);
        }
    }

    private sealed record SetActiveRequest(bool IsActive);
}
