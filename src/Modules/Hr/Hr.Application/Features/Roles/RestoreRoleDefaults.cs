using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using SharedKernel;

namespace Hr.Application.Features.Roles;

internal sealed class RestoreRoleDefaultsValidator : AbstractValidator<RestoreRoleDefaultsCommand>
{
    public RestoreRoleDefaultsValidator() => RuleFor(c => c.RoleId).NotEmpty();
}

/// <summary>RR: Identity.Roles.AssignPermissions. Sends the catalog's list through <see cref="SetRolePermissionsHandler"/>, so
/// every guard of a hand edit (G1, G3, G5, the sign-out when something is taken away) holds here too. The handler is built
/// here, not injected: the registered one opens its own transaction, and this command already runs in one. It checks the version
/// too; the row is locked here already, because this reads the role first.</summary>
internal sealed class RestoreRoleDefaultsHandler(
    HrDbContext db,
    RoleManager<AppRole> roleManager,
    IPermissionRegistry registry,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    UserManager<Employee> userManager) : ICommandHandler<RestoreRoleDefaultsCommand, string>
{
    public async Task<Result<string>> HandleAsync(RestoreRoleDefaultsCommand command, CancellationToken ct = default)
    {
        await RoleLock.AcquireAsync(db, command.RoleId, ct);
        AppRole? role = await roleManager.FindByIdAsync(command.RoleId.ToString());
        DefaultRole? definition = RoleCatalog.Find(role?.Name);
        if (definition is null)
        {
            return Result.Failure<string>(RoleErrors.NotFound);
        }

        var setPermissions = new SetRolePermissionsHandler(db, roleManager, registry, currentUser, timeProvider, userManager);
        return await setPermissions.HandleAsync(
            new SetRolePermissionsCommand(command.RoleId, RoleCatalog.PermissionsOf(definition, registry), command.ExpectedVersion), ct);
    }
}
