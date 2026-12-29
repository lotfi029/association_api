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

internal sealed class UpdateRoleValidator : AbstractValidator<UpdateRoleCommand>
{
    public UpdateRoleValidator()
    {
        RuleFor(c => c.RoleId).NotEmpty();
        RuleFor(c => c.Name).NotEmpty().MaximumLength(256);
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الدور بالعربية مطلوب.").MaximumLength(100);
        RuleFor(c => c.Description).MaximumLength(500);
    }
}

/// <summary>G2: the <c>Name</c> of each of the 15 default roles in <see cref="RoleCatalog"/> is fixed, the four system roles
/// among them (owner, 2026-12-28): the catalog finds a role by it, so a renamed one would stop being a default role. The Arabic
/// label and description are not (<see cref="AppRole.UpdateDetails"/>). The name is therefore only checked when the caller
/// actually asked for a different one - an update that leaves it unchanged must succeed. The Arabic name likewise.
/// Made on an older state of the role it is refused, like a save of the permissions (<see cref="RoleVersion"/>). Returns the
/// role's version after the save.</summary>
internal sealed class UpdateRoleHandler(RoleManager<AppRole> roleManager, HrDbContext db) : ICommandHandler<UpdateRoleCommand, string>
{
    public async Task<Result<string>> HandleAsync(UpdateRoleCommand command, CancellationToken ct = default)
    {
        await RoleLock.AcquireAsync(db, command.RoleId, ct); // before the first read, as SetRolePermissionsHandler does
        AppRole? role = await roleManager.FindByIdAsync(command.RoleId.ToString());
        if (role is null)
        {
            return Result.Failure<string>(RoleErrors.NotFound);
        }

        if (RoleVersion.IsStale(role, command.ExpectedVersion))
        {
            return Result.Failure<string>(RoleErrors.Stale);
        }

        if (!string.Equals(role.Name, command.Name, StringComparison.Ordinal))
        {
            if (RoleCatalog.Find(role.Name) is not null) // G2
            {
                return Result.Failure<string>(RoleErrors.DefaultRoleCodeIsFixed);
            }

            if (await roleManager.RoleExistsAsync(command.Name))
            {
                return Result.Failure<string>(RoleErrors.DuplicateName);
            }

            Result renamed = role.Rename(command.Name, command.Name.ToUpperInvariant());
            if (renamed.IsFailure)
            {
                return renamed.Error;
            }
        }

        string nameAr = command.NameAr!.Trim();
        if (!string.Equals(role.NameAr?.Trim(), nameAr, StringComparison.Ordinal) && await RoleArabicName.IsUsedAsync(db, nameAr, ct))
        {
            return Result.Failure<string>(RoleErrors.DuplicateNameAr);
        }

        role.UpdateDetails(nameAr, command.Description);

        try
        {
            IdentityResult updateResult = await roleManager.UpdateAsync(role);
            return updateResult.Succeeded
                ? Result.Success(RoleVersion.Of(role.ConcurrencyStamp))
                : Result.Failure<string>(RoleErrors.UpdateFailed);
        }
        catch (DbUpdateException ex) when (RoleArabicName.IsTaken(ex))
        {
            return Result.Failure<string>(RoleErrors.DuplicateNameAr);
        }
    }
}
