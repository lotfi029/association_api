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

/// <summary>FR-BEN-001's Social Status / Case Type lookups, gated on
/// <c>Beneficiaries.Settings.Manage</c> (RR: the module manages its own lists, not the app-wide <c>Settings.*</c>). New top-level routes (plan §6).</summary>
internal sealed class BeneficiaryLookupEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder socialStatuses = app.MapGroup("/api/social-statuses").WithTags("Beneficiaries");

        socialStatuses.MapGet("/", async (
            IQueryHandler<GetSocialStatusesQuery, IReadOnlyList<SocialStatusSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<SocialStatusSummary>> result = await handler.HandleAsync(new GetSocialStatusesQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        socialStatuses.MapPost("/", async (
            CreateSocialStatusCommand command, ICommandHandler<CreateSocialStatusCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/social-statuses/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        socialStatuses.MapPut("/{id:guid}", async (
            Guid id, UpdateSocialStatusRequest request, ICommandHandler<UpdateSocialStatusCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateSocialStatusCommand(id, request.NameAr, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        RouteGroupBuilder caseTypes = app.MapGroup("/api/case-types").WithTags("Beneficiaries");

        caseTypes.MapGet("/", async (
            IQueryHandler<GetCaseTypesQuery, IReadOnlyList<CaseTypeSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<CaseTypeSummary>> result = await handler.HandleAsync(new GetCaseTypesQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        caseTypes.MapPost("/", async (
            CreateCaseTypeCommand command, ICommandHandler<CreateCaseTypeCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/case-types/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        caseTypes.MapPut("/{id:guid}", async (
            Guid id, UpdateCaseTypeRequest request, ICommandHandler<UpdateCaseTypeCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateCaseTypeCommand(id, request.NameAr, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        // BS-A2 (change #7): the priority list - gated like case types; deactivate via isActive, never delete.
        RouteGroupBuilder priorities = app.MapGroup("/api/beneficiary-priorities").WithTags("Beneficiaries");

        priorities.MapGet("/", async (
            IQueryHandler<GetPrioritiesQuery, IReadOnlyList<PrioritySummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<PrioritySummary>> result = await handler.HandleAsync(new GetPrioritiesQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        priorities.MapPost("/", async (
            CreatePriorityCommand command, ICommandHandler<CreatePriorityCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/beneficiary-priorities/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        priorities.MapPut("/{id:guid}", async (
            Guid id, UpdatePriorityRequest request, ICommandHandler<UpdatePriorityCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdatePriorityCommand(id, request.NameAr, request.Rank, request.ColorToken, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);
    }

    private sealed record UpdateSocialStatusRequest(string NameAr, bool IsActive);

    private sealed record UpdateCaseTypeRequest(string NameAr, bool IsActive);

    private sealed record UpdatePriorityRequest(string NameAr, int Rank, string ColorToken, bool IsActive);
}
