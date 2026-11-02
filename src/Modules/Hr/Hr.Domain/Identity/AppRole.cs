using Hr.Domain.Errors;
using Microsoft.AspNetCore.Identity;
using SharedKernel;

namespace Hr.Domain.Identity;

internal sealed class AppRole : IdentityRole<Guid>, IAuditable
{
    private AppRole()
    {
    }

    public string? NameAr { get; private set; }
    public string? Description { get; private set; }
    public bool IsSystemRole { get; private set; }

    /// <summary>FR-ROL-002: a custom, non-system role.</summary>
    public static Result<AppRole> CreateCustom(string name, string? description, string? nameAr)
    {
        if (DomainErrors.Blank(name))
        {
            return DomainErrors.NameRequired;
        }

        return new AppRole
        {
            Name = name,
            NormalizedName = name.ToUpperInvariant(),
            Description = description,
            NameAr = nameAr,
            IsSystemRole = false,
        };
    }

    /// <summary>Seeding only (H6) - the four built-in roles (FR-ROL-001).</summary>
    public static AppRole CreateSystem(string name, string? description, string? nameAr) => new()
    {
        Name = name,
        NormalizedName = name.ToUpperInvariant(),
        Description = description,
        NameAr = nameAr,
        IsSystemRole = true,
    };

    /// <summary>Not gated by G2 - only <see cref="Rename"/> and <see cref="EnsureDeletable"/>
    /// are; a system role's Arabic label and description can still be edited freely.</summary>
    public void UpdateDetails(string? nameAr, string? description)
    {
        NameAr = nameAr;
        Description = description;
    }

    /// <summary>G2 (FR-ROL-009): a system role (Admin, HR, Manager, Employee) cannot be renamed;
    /// its permission set can otherwise be edited freely.</summary>
    public Result Rename(string name, string normalizedName)
    {
        if (IsSystemRole)
        {
            return RoleErrors.SystemRoleCannotBeRenamed;
        }

        if (DomainErrors.Blank(name))
        {
            return DomainErrors.NameRequired;
        }

        if (DomainErrors.Blank(normalizedName))
        {
            return DomainErrors.NameRequired;
        }

        Name = name;
        NormalizedName = normalizedName;

        return Result.Success();
    }

    /// <summary>G2: a system role cannot be deleted.</summary>
    public Result EnsureDeletable()
    {
        if (IsSystemRole)
        {
            return RoleErrors.SystemRoleCannotBeDeleted;
        }

        return Result.Success();
    }
}
