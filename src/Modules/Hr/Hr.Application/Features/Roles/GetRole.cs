using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Messaging;
using Hr.Contracts.Roles;
using Hr.Domain.Access;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Roles;

/// <summary>Identity.Roles.View. No validator - a missing/empty id resolves to NotFound naturally.</summary>
internal sealed class GetRoleHandler(HrDbContext db, IPermissionRegistry registry) : IQueryHandler<GetRoleQuery, RoleDetail>
{
    public async Task<Result<RoleDetail>> HandleAsync(GetRoleQuery query, CancellationToken ct = default)
    {
        // The version is read before the permissions: a save in between makes it an old one, never one newer than the list.
        var role = await db.Roles
            .Where(r => r.Id == query.RoleId)
            .Select(r => new { r.Id, r.Name, r.NameAr, r.Description, r.IsSystemRole, r.ConcurrencyStamp })
            .FirstOrDefaultAsync(ct);
        if (role is null)
        {
            return Result.Failure<RoleDetail>(RoleErrors.NotFound);
        }

        List<string> permissions = await db.RoleClaims
            .Where(rc => rc.RoleId == query.RoleId && rc.ClaimType == PermissionClaim.Type)
            .Select(rc => rc.ClaimValue!)
            .OrderBy(p => p)
            .ToListAsync(ct);

        DefaultRole? definition = RoleCatalog.Find(role.Name);
        return Result.Success(new RoleDetail(
            role.Id, role.Name!, role.NameAr, role.Description, role.IsSystemRole, permissions,
            definition?.Area, definition is not null, RoleSummaries.MatchesDefault(definition, permissions, registry),
            [.. PermissionEvaluator.ExpandImplications(permissions, registry).Order(StringComparer.Ordinal)],
            definition is null ? null : RoleCatalog.PermissionsOf(definition, registry),
            RoleVersion.Of(role.ConcurrencyStamp)));
    }
}
