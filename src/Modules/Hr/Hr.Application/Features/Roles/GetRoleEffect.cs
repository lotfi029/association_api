using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Messaging;
using Hr.Contracts;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Roles;

/// <summary>HR.Employees.AssignRoles, like the two writes it is asked before. Whoever may give or remove a role may not be
/// able to read the permission map or the roles, so the names come with the answer. No validator - a missing/empty id
/// resolves to NotFound naturally.</summary>
internal sealed class GetRoleEffectHandler(
    HrDbContext db, ICurrentUser currentUser, IEmployeeContext employeeContext, IEffectivePermissionService permissions,
    IPermissionRegistry registry)
    : IQueryHandler<GetRoleEffectQuery, RoleEffect>
{
    public async Task<Result<RoleEffect>> HandleAsync(GetRoleEffectQuery query, CancellationToken ct = default)
    {
        Result scoped = await ScopeGuard.EnsureInScopeAsync(
            db, currentUser, employeeContext, HrPermissions.Employees.View, query.EmployeeId, ct);
        if (scoped.IsFailure)
        {
            return Result.Failure<RoleEffect>(scoped.Error);
        }

        if (!await db.Roles.AnyAsync(r => r.Id == query.RoleId, ct))
        {
            return Result.Failure<RoleEffect>(RoleErrors.NotFound);
        }

        bool isHeld = await db.UserRoles.AnyAsync(m => m.UserId == query.EmployeeId && m.RoleId == query.RoleId, ct);
        IReadOnlySet<string> changed = await permissions.GetRoleEffectAsync(query.EmployeeId, query.RoleId, ct);

        return Result.Success(new RoleEffect(
            isHeld,
            [.. registry.All
                .Where(p => changed.Contains(p.Permission))
                .Select(p => new RoleEffectPermission(p.Permission, p.Module, p.LabelAr))]));
    }
}
