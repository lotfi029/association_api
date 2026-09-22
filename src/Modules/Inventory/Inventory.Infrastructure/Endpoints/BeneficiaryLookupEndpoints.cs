using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Lookups;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>FR-BEN-001's Social Status / Case Type lookups - no dedicated permission group,
/// gated on <c>Settings.View</c>/<c>Settings.Update</c> exactly like <c>ContributionKindEndpoints</c>.</summary>
internal sealed class BeneficiaryLookupEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder socialStatuses = app.MapGroup("/api/inventory/social-statuses").WithTags("Inventory.SocialStatuses");

        socialStatuses.MapGet("/", async (
            IQueryHandler<GetSocialStatusesQuery, IReadOnlyList<SocialStatusSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<SocialStatusSummary>> result = await handler.HandleAsync(new GetSocialStatusesQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.View);

        socialStatuses.MapPost("/", async (
            CreateSocialStatusCommand command, ICommandHandler<CreateSocialStatusCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/social-statuses/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.Update);

        socialStatuses.MapPut("/{id:guid}", async (
            Guid id, UpdateSocialStatusRequest request, ICommandHandler<UpdateSocialStatusCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateSocialStatusCommand(id, request.NameAr, request.NameEn, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.Update);

        RouteGroupBuilder caseTypes = app.MapGroup("/api/inventory/case-types").WithTags("Inventory.CaseTypes");

        caseTypes.MapGet("/", async (
            IQueryHandler<GetCaseTypesQuery, IReadOnlyList<CaseTypeSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<CaseTypeSummary>> result = await handler.HandleAsync(new GetCaseTypesQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.View);

        caseTypes.MapPost("/", async (
            CreateCaseTypeCommand command, ICommandHandler<CreateCaseTypeCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/case-types/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.Update);

        caseTypes.MapPut("/{id:guid}", async (
            Guid id, UpdateCaseTypeRequest request, ICommandHandler<UpdateCaseTypeCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateCaseTypeCommand(id, request.NameAr, request.NameEn, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BorrowedSettingsPermissions.Update);
    }

    private sealed record UpdateSocialStatusRequest(string NameAr, string? NameEn, bool IsActive);

    private sealed record UpdateCaseTypeRequest(string NameAr, string? NameEn, bool IsActive);
}
