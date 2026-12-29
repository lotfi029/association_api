using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Application.Features.Employees;
using Hr.Contracts;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Roles;

internal sealed class SetRolePermissionsValidator : AbstractValidator<SetRolePermissionsCommand>
{
    public SetRolePermissionsValidator()
    {
        RuleFor(c => c.RoleId).NotEmpty();
        RuleFor(c => c.Permissions).NotNull();
    }
}

/// <summary>
/// Gated on <c>Identity.Roles.Update</c>, not <c>Identity.Roles.AssignPermissions</c> - that
/// permission gates one route only, <see cref="RestoreRoleDefaultsCommand"/> (RR); here it is an internal capability check
/// (the G1/G3/G8 "does someone still hold it" existence test, and the G5/G6 escape hatch
/// below). Replaces the role's whole permission set - the caller sends the complete list, not a
/// delta.
/// <para>
/// Guard order matches the source exactly, because later checks assume earlier ones already
/// narrowed the case: G5-extension (can't elevate a role you belong to without
/// AssignPermissions) -> G3 (Admin can never lose AssignPermissions) -> G1/G8 (would this leave
/// zero enabled holders) -> G6 (can't grant beyond your own permissions).
/// </para>
/// <para>
/// association_docs#265: before all of them, a save made on an older state of the role is refused - it would undo what was
/// changed since (<see cref="RoleVersion"/>). Returns the role's version after the save.
/// </para>
/// </summary>
internal sealed class SetRolePermissionsHandler(
    HrDbContext db,
    RoleManager<AppRole> roleManager,
    IPermissionRegistry registry,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    UserManager<Employee> userManager) : ICommandHandler<SetRolePermissionsCommand, string>
{
    public async Task<Result<string>> HandleAsync(SetRolePermissionsCommand command, CancellationToken ct = default)
    {
        await RoleLock.AcquireAsync(db, command.RoleId, ct); // before the first read: no other save lands after the check below
        AppRole? role = await roleManager.FindByIdAsync(command.RoleId.ToString());
        if (role is null)
        {
            return Result.Failure<string>(RoleErrors.NotFound);
        }

        if (RoleVersion.IsStale(role, command.ExpectedVersion))
        {
            return Result.Failure<string>(RoleErrors.Stale);
        }

        string[] proposed = [.. command.Permissions.Distinct()];
        foreach (string permission in proposed)
        {
            if (!registry.Exists(permission))
            {
                return Result.Failure<string>(RoleErrors.UnknownPermission(permission));
            }
        }

        List<string> current = await db.RoleClaims
            .Where(rc => rc.RoleId == command.RoleId && rc.ClaimType == PermissionClaim.Type)
            .Select(rc => rc.ClaimValue!)
            .ToListAsync(ct);

        string[] added = [.. proposed.Except(current)];
        string[] removed = [.. current.Except(proposed)];

        var actorId = Guid.Parse(currentUser.UserId!);
        bool actorCanAssignPermissions = currentUser.HasPermission(IdentityPermissions.Roles.AssignPermissions);

        // G5-extension: without AssignPermissions, a caller who is a member of this role cannot
        // add any new permission to it (removing one is fine - that can only narrow their own
        // access, never elevate it).
        if (!actorCanAssignPermissions && added.Length > 0)
        {
            bool actorIsMember = await db.UserRoles.AnyAsync(
                ur => ur.RoleId == command.RoleId && ur.UserId == actorId, ct);
            if (actorIsMember)
            {
                return Result.Failure<string>(RoleErrors.CannotElevateOwnRole);
            }
        }

        // G3: the Admin role can never lose Identity.Roles.AssignPermissions, unconditionally -
        // checked before G1 because it does not depend on whether another holder exists.
        if (role.IsSystemRole
            && string.Equals(role.Name, SystemRoleNames.Admin, StringComparison.Ordinal)
            && !proposed.Contains(IdentityPermissions.Roles.AssignPermissions))
        {
            return Result.Failure<string>(RoleErrors.AdminMustKeepAssignPermissions);
        }

        // G1/G8: if this role currently grants AssignPermissions and the new set does not, at
        // least one other enabled employee must still hold it.
        bool currentlyGrantsIt = current.Contains(IdentityPermissions.Roles.AssignPermissions);
        if (currentlyGrantsIt && !proposed.Contains(IdentityPermissions.Roles.AssignPermissions))
        {
            bool stillHeld = await AccessRails.WouldRemainHeldAfterRoleChangeAsync(
                db, IdentityPermissions.Roles.AssignPermissions, registry, command.RoleId, proposed, timeProvider, ct);
            if (!stillHeld)
            {
                return Result.Failure<string>(RoleErrors.LastAssignPermissionsHolder);
            }
        }

        // G6: without AssignPermissions, a caller cannot grant a role any permission they do not
        // themselves hold.
        if (!actorCanAssignPermissions && proposed.Any(p => !currentUser.HasPermission(p)))
        {
            return Result.Failure<string>(RoleErrors.CannotGrantBeyondOwnPermissions);
        }

        List<IdentityRoleClaim<Guid>> existingClaims = await db.RoleClaims
            .Where(rc => rc.RoleId == command.RoleId && rc.ClaimType == PermissionClaim.Type)
            .ToListAsync(ct);
        db.RoleClaims.RemoveRange(existingClaims);
        db.RoleClaims.AddRange(proposed.Select(p => new IdentityRoleClaim<Guid>
        {
            RoleId = command.RoleId,
            ClaimType = PermissionClaim.Type,
            ClaimValue = p,
        }));
        if (added.Length > 0 || removed.Length > 0)
        {
            RoleVersion.Renew(role);
        }

        // RV1 (HR-M3, N6): the role lost permissions - end every member's live tokens now. A pure
        // addition never bumps, so editing a role never signs the organisation out for a grant. When
        // the actor is a member, their own session ends too - expected.
        if (removed.Length > 0)
        {
            foreach (Employee member in await userManager.GetUsersInRoleAsync(role.Name!))
            {
                Result bumped = await SecurityStampBump.BumpAsync(userManager, member);
                if (bumped.IsFailure)
                {
                    return bumped.Error;
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(RoleVersion.Of(role.ConcurrencyStamp));
    }
}
