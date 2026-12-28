using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Roles;

internal sealed class DeleteRoleValidator : AbstractValidator<DeleteRoleCommand>
{
    public DeleteRoleValidator() => RuleFor(c => c.RoleId).NotEmpty();
}

/// <summary>G2 (association_docs#186: any of the 15 default roles in <see cref="RoleCatalog"/>, the four system roles among
/// them), then G4 (has members) - in that order. A real
/// row delete, not a soft delete (BR-007 governs business entities; <c>AspNetRoles</c> has no
/// status column to soft-delete with, matching Association's own D74). Role claims cascade at the
/// FK - <c>IdentityDbContext</c>'s own base mapping already sets <c>OnDelete(Cascade)</c> for
/// <c>AspNetRoleClaims</c>, so no separate claim-removal step is needed the way Association's
/// SQL Server schema required.</summary>
internal sealed class DeleteRoleHandler(RoleManager<AppRole> roleManager, HrDbContext db) : ICommandHandler<DeleteRoleCommand>
{
    public async Task<Result> HandleAsync(DeleteRoleCommand command, CancellationToken ct = default)
    {
        await RoleLock.AcquireAsync(db, command.RoleId, ct); // before the first read: the members counted below are all there are
        AppRole? role = await roleManager.FindByIdAsync(command.RoleId.ToString());
        if (role is null)
        {
            return Result.Failure(RoleErrors.NotFound);
        }

        if (RoleCatalog.Find(role.Name) is not null) // G2
        {
            return Result.Failure(RoleErrors.DefaultRoleCannotBeDeleted);
        }

        int memberCount = await db.UserRoles.CountAsync(ur => ur.RoleId == command.RoleId, ct);
        if (memberCount > 0)
        {
            return Result.Failure(RoleErrors.HasMembers);
        }

        IdentityResult deleteResult = await roleManager.DeleteAsync(role);
        if (!deleteResult.Succeeded)
        {
            return Result.Failure(RoleErrors.DeleteFailed);
        }

        return Result.Success();
    }
}
