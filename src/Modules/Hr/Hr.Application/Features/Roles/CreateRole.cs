using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using SharedKernel;

namespace Hr.Application.Features.Roles;

internal sealed class CreateRoleValidator : AbstractValidator<CreateRoleCommand>
{
    public CreateRoleValidator()
    {
        RuleFor(c => c.Name).NotEmpty().MaximumLength(256);
        RuleFor(c => c.NameAr).MaximumLength(100);
        RuleFor(c => c.Description).MaximumLength(500);
    }
}

/// <summary>FR-ROL-002. A created role always starts with an empty permission set - see
/// <see cref="CreateRoleCommand"/>'s own doc comment; permissions are attached afterward via
/// <see cref="SetRolePermissionsCommand"/>.</summary>
internal sealed class CreateRoleHandler(RoleManager<AppRole> roleManager) : ICommandHandler<CreateRoleCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateRoleCommand command, CancellationToken ct = default)
    {
        if (await roleManager.RoleExistsAsync(command.Name))
        {
            return Result.Failure<Guid>(RoleErrors.DuplicateName);
        }

        Result<AppRole> roleResult = AppRole.CreateCustom(command.Name, command.Description, command.NameAr);
        if (roleResult.IsFailure)
        {
            return roleResult.Error;
        }

        AppRole role = roleResult.Value!;
        IdentityResult createResult = await roleManager.CreateAsync(role);
        if (!createResult.Succeeded)
        {
            string description = string.Join("; ", createResult.Errors.Select(e => e.Description));
            return Result.Failure<Guid>(Error.BadRequest("Role.CreateFailed", description));
        }

        return Result.Success(role.Id);
    }
}
