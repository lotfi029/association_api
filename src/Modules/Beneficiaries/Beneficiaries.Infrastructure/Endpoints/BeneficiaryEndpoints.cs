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

/// <summary>split-sup-ben Phase 4/D-SPL-3, plan §6: new top-level routes replacing the old
/// <c>/api/inventory/beneficiaries</c>/<c>/api/inventory/needs</c> - methods, request/response
/// bodies and permission gates are byte-identical to Inventory's own original.</summary>
internal sealed class BeneficiaryEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder beneficiaries = app.MapGroup("/api/beneficiaries").WithTags("Beneficiaries");

        beneficiaries.MapGet("/", async (
            IQueryHandler<GetBeneficiariesQuery, IReadOnlyList<BeneficiarySummary>> handler, HttpContext http, CancellationToken ct,
            bool includeInactive = false, string? searchText = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<BeneficiarySummary>> result =
                await handler.HandleAsync(new GetBeneficiariesQuery(includeInactive, searchText, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        beneficiaries.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetBeneficiaryQuery, BeneficiarySummary> handler, CancellationToken ct) =>
        {
            Result<BeneficiarySummary> result = await handler.HandleAsync(new GetBeneficiaryQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        beneficiaries.MapPost("/", async (
            CreateBeneficiaryCommand command, ICommandHandler<CreateBeneficiaryCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/beneficiaries/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Create);

        beneficiaries.MapPut("/{id:guid}", async (
            Guid id, UpdateBeneficiaryRequest request, ICommandHandler<UpdateBeneficiaryCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateBeneficiaryCommand(
                id, request.FullNameAr, request.FullNameEn, request.NationalId, request.DateOfBirth, request.Phone,
                request.SocialStatusId, request.CaseTypeId, request.HouseholdSize, request.Address, request.Notes), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        beneficiaries.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetBeneficiaryActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetBeneficiaryActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.ChangeStatus);

        beneficiaries.MapGet("/{beneficiaryId:guid}/needs", async (
            Guid beneficiaryId, IQueryHandler<GetNeedsByBeneficiaryQuery, IReadOnlyList<NeedSummary>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<NeedSummary>> result = await handler.HandleAsync(new GetNeedsByBeneficiaryQuery(beneficiaryId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Needs.View);

        RouteGroupBuilder needs = app.MapGroup("/api/needs").WithTags("Beneficiaries");

        // B1.2-4: the flat, paged needs list - a "/" route added before "/{id:guid}" so a caller
        // never needs a beneficiary id up front.
        needs.MapGet("/", async (
            IQueryHandler<GetNeedsListQuery, NeedListPage> handler, CancellationToken ct,
            string? status = null, Guid? beneficiaryId = null, Guid? productId = null, int page = 0, int pageSize = 50) =>
        {
            Result<NeedListPage> result = await handler.HandleAsync(
                new GetNeedsListQuery(status, beneficiaryId, productId, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Needs.View);

        needs.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetNeedQuery, NeedSummary> handler, CancellationToken ct) =>
        {
            Result<NeedSummary> result = await handler.HandleAsync(new GetNeedQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Needs.View);

        needs.MapPost("/", async (
            CreateNeedCommand command, ICommandHandler<CreateNeedCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/needs/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Needs.Create);

        needs.MapPut("/{id:guid}", async (
            Guid id, UpdateNeedRequest request, ICommandHandler<UpdateNeedCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateNeedCommand(id, request.RequiredQuantity, request.EndDate, request.Notes), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Needs.Update);

        needs.MapPut("/{id:guid}/pause", async (
            Guid id, ICommandHandler<PauseNeedCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new PauseNeedCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Needs.ChangeStatus);

        needs.MapPut("/{id:guid}/resume", async (
            Guid id, ICommandHandler<ResumeNeedCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ResumeNeedCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Needs.ChangeStatus);

        needs.MapPut("/{id:guid}/complete", async (
            Guid id, ICommandHandler<CompleteNeedCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CompleteNeedCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Needs.ChangeStatus);

        needs.MapPut("/{id:guid}/cancel", async (
            Guid id, CancelNeedRequest request, ICommandHandler<CancelNeedCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelNeedCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Needs.Cancel);
    }

    private sealed record UpdateBeneficiaryRequest(
        string FullNameAr, string? FullNameEn, string? NationalId, DateOnly? DateOfBirth, string? Phone,
        Guid SocialStatusId, Guid CaseTypeId, int? HouseholdSize, string? Address, string? Notes);

    private sealed record SetActiveRequest(bool IsActive);

    private sealed record UpdateNeedRequest(decimal RequiredQuantity, DateOnly? EndDate, string? Notes);

    private sealed record CancelNeedRequest(string Reason);
}
