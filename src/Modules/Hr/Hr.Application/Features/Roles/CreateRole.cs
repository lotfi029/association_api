using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Roles;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Roles;

internal sealed class CreateRoleValidator : AbstractValidator<CreateRoleCommand>
{
    public CreateRoleValidator()
    {
        RuleFor(c => c.Name).NotEmpty().MaximumLength(256);
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الدور بالعربية مطلوب.").MaximumLength(100);
        RuleFor(c => c.Description).MaximumLength(500);
    }
}

/// <summary>FR-ROL-002. A created role always starts with an empty permission set - see
/// <see cref="CreateRoleCommand"/>'s own doc comment; permissions are attached afterward via
/// <see cref="SetRolePermissionsCommand"/>.</summary>
internal sealed class CreateRoleHandler(RoleManager<AppRole> roleManager, HrDbContext db) : ICommandHandler<CreateRoleCommand, CreatedRole>
{
    public async Task<Result<CreatedRole>> HandleAsync(CreateRoleCommand command, CancellationToken ct = default)
    {
        if (await roleManager.RoleExistsAsync(command.Name))
        {
            return Result.Failure<CreatedRole>(RoleErrors.DuplicateName);
        }

        string nameAr = command.NameAr!.Trim();
        if (await RoleArabicName.IsUsedAsync(db, nameAr, ct))
        {
            return Result.Failure<CreatedRole>(RoleErrors.DuplicateNameAr);
        }

        Result<AppRole> roleResult = AppRole.CreateCustom(command.Name, command.Description, nameAr);
        if (roleResult.IsFailure)
        {
            return roleResult.Error;
        }

        AppRole role = roleResult.Value!;
        try
        {
            IdentityResult createResult = await roleManager.CreateAsync(role);
            return createResult.Succeeded
                ? Result.Success(new CreatedRole(role.Id, RoleVersion.Of(role.ConcurrencyStamp)))
                : Result.Failure<CreatedRole>(RoleErrors.CreateFailed);
        }
        catch (DbUpdateException ex) when (RoleArabicName.IsTaken(ex))
        {
            return Result.Failure<CreatedRole>(RoleErrors.DuplicateNameAr);
        }
    }
}
