using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.Permissions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Hr.Infrastructure.Endpoints;

/// <summary>
/// H5 - 9 operations, every one gated on <c>HR.Employees.AssignPermissions</c> (RR: the catalog also on
/// <c>Identity.Roles.View</c>), matching the
/// source exactly (not <c>Identity.Roles.AssignPermissions</c>, which gates nothing directly -
/// see CLAUDE.md's H4 correction). Two routes are genuinely new relative to Association (no
/// dispatched query existed for either in the WPF source, since its UI read the in-process
/// registry directly - see PROGRESS.md's H5 entry): the permission catalog and the employee
/// picker both need a real endpoint here that they never needed there.
/// </summary>
internal sealed class PermissionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder permissions = app.MapGroup("/api/permissions").WithTags("Permissions");

        permissions.MapGet("/catalog", async (
            IQueryHandler<GetPermissionCatalogQuery, IReadOnlyList<PermissionCatalogEntry>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<PermissionCatalogEntry>> result = await handler.HandleAsync(new GetPermissionCatalogQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(HrPermissions.Employees.AssignPermissions, IdentityPermissions.Roles.View); // RR: who reads the roles (the Auditor) reads the permissions' names

        permissions.MapGet("/employee-picker", async (
            IQueryHandler<GetEmployeePermissionPickerQuery, IReadOnlyList<EmployeePickerEntry>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<EmployeePickerEntry>> result = await handler.HandleAsync(new GetEmployeePermissionPickerQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.AssignPermissions);

        permissions.MapGet("/expiring", async (
            IQueryHandler<GetExpiringOverridesQuery, IReadOnlyList<ExpiringOverride>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<ExpiringOverride>> result = await handler.HandleAsync(new GetExpiringOverridesQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.AssignPermissions);

        RouteGroupBuilder employeePermissions = app.MapGroup("/api/employees/{employeeId:guid}/permissions").WithTags("Permissions");

        employeePermissions.MapGet("/map", async (
            Guid employeeId, IQueryHandler<GetPermissionMapQuery, PermissionMap> handler, CancellationToken ct) =>
        {
            Result<PermissionMap> result = await handler.HandleAsync(new GetPermissionMapQuery(employeeId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.AssignPermissions);

        employeePermissions.MapGet("/{permission}/explain", async (
            Guid employeeId, string permission, IQueryHandler<ExplainPermissionQuery, PermissionExplanation> handler, CancellationToken ct) =>
        {
            Result<PermissionExplanation> result = await handler.HandleAsync(new ExplainPermissionQuery(employeeId, permission), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.AssignPermissions);

        employeePermissions.MapPost("/grant", async (
            Guid employeeId, GrantOverrideRequest request, ICommandHandler<GrantOverrideCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(
                new GrantOverrideCommand(employeeId, request.Permission, request.Reason, request.ExpiresAt), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.AssignPermissions);

        employeePermissions.MapPost("/deny", async (
            Guid employeeId, DenyOverrideRequest request, ICommandHandler<DenyOverrideCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(
                new DenyOverrideCommand(employeeId, request.Permission, request.Reason, request.ExpiresAt), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.AssignPermissions);

        employeePermissions.MapDelete("/{permission}", async (
            Guid employeeId, string permission, ICommandHandler<ResetOverrideCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ResetOverrideCommand(employeeId, permission), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.AssignPermissions);

        employeePermissions.MapPost("/batch", async (
            Guid employeeId, ApplyOverrideBatchRequest request, ICommandHandler<ApplyOverrideBatchCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ApplyOverrideBatchCommand(employeeId, request.Reason, request.Items), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.AssignPermissions);
    }

    private sealed record GrantOverrideRequest(string Permission, string Reason, DateTimeOffset? ExpiresAt);

    private sealed record DenyOverrideRequest(string Permission, string Reason, DateTimeOffset? ExpiresAt);

    private sealed record ApplyOverrideBatchRequest(string Reason, IReadOnlyList<OverrideBatchItem> Items);
}
