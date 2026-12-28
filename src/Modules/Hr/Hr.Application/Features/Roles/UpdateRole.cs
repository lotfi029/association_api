using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure.Access;
using Microsoft.AspNetCore.Identity;
using SharedKernel;

namespace Hr.Application.Features.Roles;

internal sealed class UpdateRoleValidator : AbstractValidator<UpdateRoleCommand>
{
    public UpdateRoleValidator()
    {
        RuleFor(c => c.RoleId).NotEmpty();
        RuleFor(c => c.Name).NotEmpty().MaximumLength(256);
        RuleFor(c => c.NameAr).MaximumLength(100);
        RuleFor(c => c.Description).MaximumLength(500);
    }
}

/// <summary>G2: the <c>Name</c> of each of the 15 default roles in <see cref="RoleCatalog"/> is fixed, the four system roles
/// among them (owner, 2026-12-28): the catalog finds a role by it, so a renamed one would stop being a default role. The Arabic
/// label and description are not (<see cref="AppRole.UpdateDetails"/>). The name is therefore only checked when the caller
/// actually asked for a different one - an update that leaves it unchanged must succeed.</summary>
internal sealed class UpdateRoleHandler(RoleManager<AppRole> roleManager) : ICommandHandler<UpdateRoleCommand>
{
    public async Task<Result> HandleAsync(UpdateRoleCommand command, CancellationToken ct = default)
    {
        AppRole? role = await roleManager.FindByIdAsync(command.RoleId.ToString());
        if (role is null)
        {
            return Result.Failure(RoleErrors.NotFound);
        }

        if (!string.Equals(role.Name, command.Name, StringComparison.Ordinal))
        {
            if (RoleCatalog.Find(role.Name) is not null) // G2
            {
                return Result.Failure(RoleErrors.DefaultRoleCodeIsFixed);
            }

            if (await roleManager.RoleExistsAsync(command.Name))
            {
                return Result.Failure(RoleErrors.DuplicateName);
            }

            Result renamed = role.Rename(command.Name, command.Name.ToUpperInvariant());
            if (renamed.IsFailure)
            {
                return renamed.Error;
            }
        }

        role.UpdateDetails(command.NameAr, command.Description);

        IdentityResult updateResult = await roleManager.UpdateAsync(role);
        if (!updateResult.Succeeded)
        {
            string description = string.Join("; ", updateResult.Errors.Select(e => e.Description));
            return Result.Failure(Error.BadRequest("Role.UpdateFailed", description));
        }

        return Result.Success();
    }
}
