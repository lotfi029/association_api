using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.Lookups;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Hr.Infrastructure.Endpoints;

/// <summary>
/// H9 - JobTitles/ContractTypes CRUD, 8 operations. Gated on the borrowed <c>Settings.*</c>
/// constants throughout (H1's ruling on the FR §4.1 gap - no dedicated lookup permission exists).
/// H1's own doc comment on <c>JobTitle</c>/<c>ContractType</c> also names a second, lower-privilege
/// read path - a picker gated on <c>HR.Employees.View</c> for the Employee create/edit screen -
/// but that screen doesn't exist yet (H11). Building a second, differently-gated read endpoint
/// now, speculatively, for a consumer that isn't there to prove it against would be exactly the
/// kind of guess CLAUDE.md's own rule warns against; left for H11 to add if it turns out to need
/// its own gate rather than reusing these.
/// </summary>
internal sealed class LookupEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder jobTitles = app.MapGroup("/api/job-titles").WithTags("Lookups");

        jobTitles.MapGet("/", async (
            IQueryHandler<GetJobTitlesQuery, IReadOnlyList<JobTitleSummary>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<JobTitleSummary>> result = await handler.HandleAsync(new GetJobTitlesQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(SettingsPermissions.View);

        jobTitles.MapGet("/{id:int}", async (
            int id, IQueryHandler<GetJobTitleQuery, JobTitleSummary> handler, CancellationToken ct) =>
        {
            Result<JobTitleSummary> result = await handler.HandleAsync(new GetJobTitleQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(SettingsPermissions.View);

        jobTitles.MapPost("/", async (
            CreateJobTitleCommand command, ICommandHandler<CreateJobTitleCommand, int> handler, CancellationToken ct) =>
        {
            Result<int> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/job-titles/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(SettingsPermissions.Update);

        jobTitles.MapPut("/{id:int}", async (
            int id, UpdateJobTitleRequest request, ICommandHandler<UpdateJobTitleCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(
                new UpdateJobTitleCommand(id, request.NameAr, request.NameEn, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(SettingsPermissions.Update);

        RouteGroupBuilder contractTypes = app.MapGroup("/api/contract-types").WithTags("Lookups");

        contractTypes.MapGet("/", async (
            IQueryHandler<GetContractTypesQuery, IReadOnlyList<ContractTypeSummary>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<ContractTypeSummary>> result = await handler.HandleAsync(new GetContractTypesQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(SettingsPermissions.View);

        contractTypes.MapGet("/{id:int}", async (
            int id, IQueryHandler<GetContractTypeQuery, ContractTypeSummary> handler, CancellationToken ct) =>
        {
            Result<ContractTypeSummary> result = await handler.HandleAsync(new GetContractTypeQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(SettingsPermissions.View);

        contractTypes.MapPost("/", async (
            CreateContractTypeCommand command, ICommandHandler<CreateContractTypeCommand, int> handler, CancellationToken ct) =>
        {
            Result<int> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/contract-types/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(SettingsPermissions.Update);

        contractTypes.MapPut("/{id:int}", async (
            int id, UpdateContractTypeRequest request, ICommandHandler<UpdateContractTypeCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(
                new UpdateContractTypeCommand(id, request.NameAr, request.NameEn, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(SettingsPermissions.Update);
    }

    private sealed record UpdateJobTitleRequest(string NameAr, string? NameEn, bool IsActive);

    private sealed record UpdateContractTypeRequest(string NameAr, string? NameEn, bool IsActive);
}
