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

    /// <summary>For any role, a default one too: only the code name of a default role is fixed (G2).</summary>
    public void UpdateDetails(string? nameAr, string? description)
    {
        NameAr = nameAr;
        Description = description;
    }

    /// <summary>The caller refuses a default role first (G2, FR-ROL-009): the domain does not know which roles are.</summary>
    public Result Rename(string name, string normalizedName)
    {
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

    /// <summary>For whoever changes the role's permissions: a save made from the state before is then refused
    /// (association_docs#265).</summary>
    public void RenewVersion() => ConcurrencyStamp = Guid.NewGuid().ToString();
}
