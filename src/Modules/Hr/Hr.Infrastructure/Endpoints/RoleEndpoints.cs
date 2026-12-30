using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.Roles;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Hr.Infrastructure.Endpoints;

/// <summary>
/// H4 - 10 operations (12 with RR's restore-defaults and association_docs#179's role effect), not the plan's placeholder count of 8 (see PROGRESS.md's H4 entry for the
/// correction, same pattern as H1's 41-not-34 permission count). <c>/api/roles/*</c> is the
/// roles-administration surface (Identity.Roles.*); <c>/api/employees/{employeeId}/roles</c> is
/// the employee-detail role-assignment surface (HR.Employees.AssignRoles) - matching Association's
/// own split, not one flat set of endpoints.
/// </summary>
internal sealed class RoleEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder roles = app.MapGroup("/api/roles").WithTags("Roles");

        roles.MapGet("/", async (IQueryHandler<GetRolesQuery, IReadOnlyList<RoleSummary>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<RoleSummary>> result = await handler.HandleAsync(new GetRolesQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(IdentityPermissions.Roles.View);

        roles.MapGet("/{roleId:guid}", async (
            Guid roleId, IQueryHandler<GetRoleQuery, RoleDetail> handler, CancellationToken ct) =>
        {
            Result<RoleDetail> result = await handler.HandleAsync(new GetRoleQuery(roleId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(IdentityPermissions.Roles.View);

        roles.MapGet("/{roleId:guid}/members", async (
            Guid roleId, IQueryHandler<GetRoleMembersQuery, IReadOnlyList<RoleMember>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<RoleMember>> result = await handler.HandleAsync(new GetRoleMembersQuery(roleId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(IdentityPermissions.Roles.View);

        roles.MapPost("/", async (
            CreateRoleCommand command, HttpContext http, ICommandHandler<CreateRoleCommand, CreatedRole> handler, CancellationToken ct) =>
        {
            Result<CreatedRole> result = await handler.HandleAsync(command, ct);
            return result.Match(
                role =>
                {
                    SetVersion(http, role.Version);
                    return Results.Created($"/api/roles/{role.Id}", new { id = role.Id });
                },
                r => r.ToProblem());
        }).RequirePermission(IdentityPermissions.Roles.Create);

        roles.MapPut("/{roleId:guid}", async (
            Guid roleId, UpdateRoleRequest request, HttpContext http, ICommandHandler<UpdateRoleCommand, string> handler, CancellationToken ct) =>
        {
            Result<string> result = await handler.HandleAsync(
                new UpdateRoleCommand(roleId, request.Name, request.NameAr, request.Description, ExpectedVersion(http)), ct);
            return Saved(http, result);
        }).RequirePermission(IdentityPermissions.Roles.Update);

        roles.MapDelete("/{roleId:guid}", async (
            Guid roleId, ICommandHandler<DeleteRoleCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new DeleteRoleCommand(roleId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(IdentityPermissions.Roles.Delete);

        roles.MapPut("/{roleId:guid}/permissions", async (
            Guid roleId, SetRolePermissionsRequest request, HttpContext http, ICommandHandler<SetRolePermissionsCommand, string> handler, CancellationToken ct) =>
        {
            Result<string> result = await handler.HandleAsync(new SetRolePermissionsCommand(roleId, request.Permissions, ExpectedVersion(http)), ct);
            return Saved(http, result);
        }).RequirePermission(IdentityPermissions.Roles.Update);

        // RR: back to the default definition (RoleCatalog); 404 for a role that has none.
        roles.MapPost("/{roleId:guid}/restore-defaults", async (
            Guid roleId, HttpContext http, ICommandHandler<RestoreRoleDefaultsCommand, string> handler, CancellationToken ct) =>
        {
            Result<string> result = await handler.HandleAsync(new RestoreRoleDefaultsCommand(roleId, ExpectedVersion(http)), ct);
            return Saved(http, result);
        }).RequirePermission(IdentityPermissions.Roles.AssignPermissions);

        RouteGroupBuilder employeeRoles = app.MapGroup("/api/employees/{employeeId:guid}/roles").WithTags("Roles");

        employeeRoles.MapGet("/", async (
            Guid employeeId, IQueryHandler<GetEmployeeRolesQuery, IReadOnlyList<RoleSummary>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<RoleSummary>> result = await handler.HandleAsync(new GetEmployeeRolesQuery(employeeId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.AssignRoles);

        // What giving the role would add to the person, or removing it take away.
        employeeRoles.MapGet("/{roleId:guid}/effect", async (
            Guid employeeId, Guid roleId, IQueryHandler<GetRoleEffectQuery, RoleEffect> handler, CancellationToken ct) =>
        {
            Result<RoleEffect> result = await handler.HandleAsync(new GetRoleEffectQuery(employeeId, roleId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.AssignRoles);

        employeeRoles.MapPost("/{roleId:guid}", async (
            Guid employeeId, Guid roleId, ICommandHandler<AssignRoleCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new AssignRoleCommand(employeeId, roleId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.AssignRoles);

        employeeRoles.MapDelete("/{roleId:guid}", async (
            Guid employeeId, Guid roleId, ICommandHandler<RemoveRoleCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveRoleCommand(employeeId, roleId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(HrPermissions.Employees.AssignRoles);
    }

    /// <summary>The <c>RoleDetail.Version</c> in <c>If-Match</c>, quoted or not (<c>"v"</c>, <c>W/"v"</c>, <c>v</c>). No header, no
    /// check: null. Anything that is not the current version is 409 <c>Role.Stale</c>.</summary>
    private static string? ExpectedVersion(HttpContext http)
    {
        string raw = http.Request.Headers.IfMatch.ToString().Trim();
        if (raw.Length == 0)
        {
            return null;
        }

        return (raw.StartsWith("W/", StringComparison.Ordinal) ? raw[2..] : raw).Trim('"');
    }

    /// <summary>204, with the role's new version in <c>ETag</c> for the next save.</summary>
    private static IResult Saved(HttpContext http, Result<string> result)
    {
        if (result.IsFailure)
        {
            return result.ToProblem();
        }

        SetVersion(http, result.Value!);
        return Results.NoContent();
    }

    private static void SetVersion(HttpContext http, string version) => http.Response.Headers.ETag = $"\"{version}\"";

    private sealed record UpdateRoleRequest(string Name, string? NameAr, string? Description);

    private sealed record SetRolePermissionsRequest(IReadOnlyList<string> Permissions);
}
