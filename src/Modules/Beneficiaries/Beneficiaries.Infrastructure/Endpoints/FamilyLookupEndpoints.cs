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

/// <summary>FAM-A2 (plan §2.3): the four member/family lookups - education, work, health and income statuses. The admin
/// CRUD is gated <c>Beneficiaries.Settings.Manage</c> (RR) like social statuses; deactivate via <c>isActive</c>, never
/// delete. The role-safe pickers live under <c>/api/beneficiaries/lookups/*</c>, gated <c>Inventory.Families.View</c>
/// (the B1.2-2 shape). The health-status NAMES are not personal data; a member's health status is
/// (<c>Inventory.Families.Members.Health</c>).</summary>
internal sealed class FamilyLookupEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder[] pickers = [app.MapGroup("/api/families/lookups").WithTags("Families")] /* FIX-B1: the /api/beneficiaries alias answers 410 */;

        RouteGroupBuilder educationStatuses = app.MapGroup("/api/education-statuses").WithTags("Beneficiaries");

        educationStatuses.MapGet("/", async (
            IQueryHandler<GetEducationStatusesQuery, IReadOnlyList<EducationStatusSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<EducationStatusSummary>> result = await handler.HandleAsync(new GetEducationStatusesQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        educationStatuses.MapPost("/", async (
            CreateEducationStatusCommand command, ICommandHandler<CreateEducationStatusCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/education-statuses/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        educationStatuses.MapPut("/{id:guid}", async (
            Guid id, LookupUpdateRequest request, ICommandHandler<UpdateEducationStatusCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateEducationStatusCommand(id, request.NameAr, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        foreach (RouteGroupBuilder lookups in pickers)
        {
            lookups.MapGet("/education-statuses", async (
                IQueryHandler<GetEducationStatusesQuery, IReadOnlyList<EducationStatusSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
            {
                Result<IReadOnlyList<EducationStatusSummary>> result = await handler.HandleAsync(new GetEducationStatusesQuery(includeInactive), ct);
                return result.Match(
                    summaries => Results.Ok(summaries.Select(s => new EducationStatusLookupItem(s.Id, s.NameAr, s.IsActive)).ToList()),
                    r => r.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);
        }

        RouteGroupBuilder workStatuses = app.MapGroup("/api/work-statuses").WithTags("Beneficiaries");

        workStatuses.MapGet("/", async (
            IQueryHandler<GetWorkStatusesQuery, IReadOnlyList<WorkStatusSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<WorkStatusSummary>> result = await handler.HandleAsync(new GetWorkStatusesQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        workStatuses.MapPost("/", async (
            CreateWorkStatusCommand command, ICommandHandler<CreateWorkStatusCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/work-statuses/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        workStatuses.MapPut("/{id:guid}", async (
            Guid id, LookupUpdateRequest request, ICommandHandler<UpdateWorkStatusCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateWorkStatusCommand(id, request.NameAr, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        foreach (RouteGroupBuilder lookups in pickers)
        {
            lookups.MapGet("/work-statuses", async (
                IQueryHandler<GetWorkStatusesQuery, IReadOnlyList<WorkStatusSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
            {
                Result<IReadOnlyList<WorkStatusSummary>> result = await handler.HandleAsync(new GetWorkStatusesQuery(includeInactive), ct);
                return result.Match(
                    summaries => Results.Ok(summaries.Select(s => new WorkStatusLookupItem(s.Id, s.NameAr, s.IsActive)).ToList()),
                    r => r.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);
        }

        RouteGroupBuilder healthStatuses = app.MapGroup("/api/health-statuses").WithTags("Beneficiaries");

        healthStatuses.MapGet("/", async (
            IQueryHandler<GetHealthStatusesQuery, IReadOnlyList<HealthStatusSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<HealthStatusSummary>> result = await handler.HandleAsync(new GetHealthStatusesQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        healthStatuses.MapPost("/", async (
            CreateHealthStatusCommand command, ICommandHandler<CreateHealthStatusCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/health-statuses/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        healthStatuses.MapPut("/{id:guid}", async (
            Guid id, LookupUpdateRequest request, ICommandHandler<UpdateHealthStatusCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateHealthStatusCommand(id, request.NameAr, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        foreach (RouteGroupBuilder lookups in pickers)
        {
            lookups.MapGet("/health-statuses", async (
                IQueryHandler<GetHealthStatusesQuery, IReadOnlyList<HealthStatusSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
            {
                Result<IReadOnlyList<HealthStatusSummary>> result = await handler.HandleAsync(new GetHealthStatusesQuery(includeInactive), ct);
                return result.Match(
                    summaries => Results.Ok(summaries.Select(s => new HealthStatusLookupItem(s.Id, s.NameAr, s.IsActive)).ToList()),
                    r => r.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);
        }

        RouteGroupBuilder incomeStatuses = app.MapGroup("/api/income-statuses").WithTags("Beneficiaries");

        incomeStatuses.MapGet("/", async (
            IQueryHandler<GetIncomeStatusesQuery, IReadOnlyList<IncomeStatusSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<IncomeStatusSummary>> result = await handler.HandleAsync(new GetIncomeStatusesQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        incomeStatuses.MapPost("/", async (
            CreateIncomeStatusCommand command, ICommandHandler<CreateIncomeStatusCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/income-statuses/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        incomeStatuses.MapPut("/{id:guid}", async (
            Guid id, LookupUpdateRequest request, ICommandHandler<UpdateIncomeStatusCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateIncomeStatusCommand(id, request.NameAr, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Settings.Manage);

        foreach (RouteGroupBuilder lookups in pickers)
        {
            lookups.MapGet("/income-statuses", async (
                IQueryHandler<GetIncomeStatusesQuery, IReadOnlyList<IncomeStatusSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
            {
                Result<IReadOnlyList<IncomeStatusSummary>> result = await handler.HandleAsync(new GetIncomeStatusesQuery(includeInactive), ct);
                return result.Match(
                    summaries => Results.Ok(summaries.Select(s => new IncomeStatusLookupItem(s.Id, s.NameAr, s.IsActive)).ToList()),
                    r => r.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);
        }
    }

    private sealed record LookupUpdateRequest(string NameAr, bool IsActive);
}
