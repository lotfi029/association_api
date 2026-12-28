using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Hr.Contracts.Permissions;
using Hr.Domain.Access;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Permissions;

internal sealed class GetPermissionMapValidator : AbstractValidator<GetPermissionMapQuery>
{
    public GetPermissionMapValidator() => RuleFor(q => q.EmployeeId).NotEmpty();
}

/// <summary>
/// HR.Employees.AssignPermissions. AM.11's screen (S7): every registered permission, with where
/// it comes from for this employee. Ported from Association's
/// <c>UserPermissionService.GetPermissionMapAsync</c> - ordering and field derivation match the
/// source exactly, with one deliberate resolution of a source inconsistency: the source computes
/// "lapsed" two different ways in two places (this method's own inline <c>ExpiresAt &lt;= now</c>
/// vs. <c>ExplainAsync</c>'s <c>UserPermissionOverride.IsExpired</c>, which is strict <c>&gt;</c>).
/// This port uses <see cref="UserPermissionOverride.IsExpired"/> - already the canonical
/// definition in this codebase since H1 (also what <c>ExplainPermissionHandler</c> uses) -
/// consistently in both places, rather than reproducing the source's own boundary drift.
/// SEC-2/B1: now scope-checked via <c>ScopeGuard</c>; R1 lets a caller read their own permission
/// map this way without needing a separate carve-out.
/// </summary>
internal sealed class GetPermissionMapHandler(
    HrDbContext db, UserManager<Employee> userManager, IPermissionRegistry registry, ICurrentUser currentUser,
    IEmployeeContext employeeContext, TimeProvider timeProvider, IEffectivePermissionService permissions)
    : IQueryHandler<GetPermissionMapQuery, PermissionMap>
{
    public async Task<Result<PermissionMap>> HandleAsync(GetPermissionMapQuery query, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, query.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return Result.Failure<PermissionMap>(scoped.Error);
        }

        Employee? employee = await userManager.FindByIdAsync(query.EmployeeId.ToString());
        if (employee is null)
        {
            return Result.Failure<PermissionMap>(EmployeeErrors.NotFound);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();

        var roles = await (
            from ur in db.UserRoles
            join r in db.Roles on ur.RoleId equals r.Id
            where ur.UserId == query.EmployeeId
            select new { r.Id, r.Name, r.NameAr }).ToListAsync(ct);
        List<Guid> roleIds = [.. roles.Select(r => r.Id)];

        var roleClaims = await (
            from rc in db.RoleClaims
            where rc.ClaimType == PermissionClaim.Type && roleIds.Contains(rc.RoleId)
            select new { rc.RoleId, rc.ClaimValue }).ToListAsync(ct);
        var roleNameById = roles.ToDictionary(r => r.Id, r => r.Name!);
        var nameArByRoleName = roles.ToDictionary(r => r.Name!, r => r.NameAr ?? r.Name!, StringComparer.Ordinal);

        Dictionary<string, HashSet<string>> grantingRolesByPermission = PermissionEvaluator.BuildGrantingRolesMap(
            [.. roleClaims.Select(rc => (roleNameById[rc.RoleId], rc.ClaimValue!))], registry);

        var overrides = await db.UserPermissionOverrides
            .Where(o => o.UserId == query.EmployeeId)
            .Select(o => new { Override = o, MadeByNameAr = o.GrantedBy.FirstNameAr + " " + o.GrantedBy.LastNameAr })
            .ToListAsync(ct);
        var overrideByPermission = overrides.ToDictionary(o => o.Override.Permission, StringComparer.Ordinal);

        // RV6 (HR-L2): granted or not is the evaluator's answer (implications and deny expansion included), so the map
        // agrees with the token; roles and the override stay as the explanation.
        IReadOnlySet<string> effective = await permissions.GetPermissionNamesAsync(query.EmployeeId, ct);
        List<PermissionSource> rows = [];
        foreach (PermissionDefinition definition in registry.All)
        {
            List<string> grantingRoleNames = grantingRolesByPermission.TryGetValue(definition.Permission, out HashSet<string>? names)
                ? [.. names]
                : [];

            var found = overrideByPermission.GetValueOrDefault(definition.Permission);
            UserPermissionOverride? over = found?.Override;

            bool isLapsed = over is not null && over.IsExpired(now);

            OverrideState state = over is null
                ? OverrideState.Inherited
                : over.IsGranted ? OverrideState.Granted : OverrideState.Denied;

            bool isGranted = effective.Contains(definition.Permission);

            rows.Add(new PermissionSource(
                definition.Permission, isGranted, state.ToString(), grantingRoleNames, over?.ExpiresAt, isLapsed,
                over?.Reason, found?.MadeByNameAr, [.. grantingRoleNames.Select(n => nameArByRoleName[n])]));
        }

        return Result.Success(new PermissionMap(query.EmployeeId, rows));
    }
}
