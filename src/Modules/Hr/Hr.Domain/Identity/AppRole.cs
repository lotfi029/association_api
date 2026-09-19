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
    public static AppRole CreateCustom(string name, string? description, string? nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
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
    public void Rename(string name, string normalizedName)
    {
        if (IsSystemRole)
        {
            throw new InvalidOperationException($"System role '{Name}' cannot be renamed (G2).");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedName);
        Name = name;
        NormalizedName = normalizedName;
    }

    /// <summary>G2: a system role cannot be deleted.</summary>
    public void EnsureDeletable()
    {
        if (IsSystemRole)
        {
            throw new InvalidOperationException($"System role '{Name}' cannot be deleted (G2).");
        }
    }
}
