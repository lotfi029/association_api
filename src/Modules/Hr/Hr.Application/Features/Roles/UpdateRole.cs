using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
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

/// <summary>G2: a system role's <c>Name</c> is protected (<see cref="AppRole.Rename"/> throws),
/// but its Arabic label/description are not (<see cref="AppRole.UpdateDetails"/> - see that
/// method's own doc comment). <c>Rename</c> is therefore only attempted when the caller actually
/// asked for a different name, not unconditionally on every update - an idempotent "update a
/// system role's description, name left unchanged" call must succeed, not be rejected by G2 for a
/// rename nobody requested.</summary>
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
            if (await roleManager.RoleExistsAsync(command.Name))
            {
                return Result.Failure(RoleErrors.DuplicateName);
            }

            try
            {
                role.Rename(command.Name, command.Name.ToUpperInvariant());
            }
            catch (InvalidOperationException)
            {
                return Result.Failure(RoleErrors.SystemRoleCannotBeRenamed);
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
