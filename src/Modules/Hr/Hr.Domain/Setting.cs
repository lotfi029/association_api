using Hr.Domain.Errors;
using SharedKernel;
namespace Hr.Domain;

/// <summary>
/// A generic key-value configuration row, matching Association's own <c>shared.Settings</c>
/// shape (owned there by the Notification module, out of scope here) - password policy
/// (FR-ACT-005) and the access-policy settings H7's <c>Policy</c> feature reads/writes. Named
/// <c>Setting</c> rather than "LoginAccessPolicy" (the plan's original guess): Association's
/// <c>LoginAccessEvaluator</c> - the thing that name actually referred to - turned out to be
/// entirely attendance-gated-login logic (holidays, work schedules, check-in state), which does
/// not survive the attendance scope trim. What DOES survive is the plain settings row password
/// policy and lockout configuration are stored in.
/// <para>
/// No <c>Entity</c> base - the string <see cref="Key"/> IS the primary key, matching the source
/// schema (<c>PK_Settings ([Key])</c>).
/// </para>
/// <para>FIX-I4: <see cref="IAuditable"/> - a change of a setting (the password policy page) writes its audit row, so the
/// audit log shows who changed the policy and from what.</para>
/// </summary>
internal sealed class Setting : IAuditable
{
    private Setting()
    {
    }

    public string Key { get; private set; } = null!;
    public string Value { get; private set; } = null!;
    public string Category { get; private set; } = null!;
    public string? Description { get; private set; }
    public DateTimeOffset? ModifiedAt { get; private set; }
    public Guid? ModifiedBy { get; private set; }

    /// <summary>Seeding only (H6) - every setting exists from the seeder, never created ad hoc by
    /// a feature handler.</summary>
    public static Result<Setting> Seed(string key, string value, string category, string? description = null)
    {
        if (DomainErrors.Blank(key))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(value))
        {
            return DomainErrors.ValueRequired;
        }

        if (DomainErrors.Blank(category))
        {
            return DomainErrors.ValueRequired;
        }

        return new Setting { Key = key, Value = value, Category = category, Description = description };
    }

    public Result SetValue(string value, Guid modifiedBy, DateTimeOffset now)
    {
        if (DomainErrors.Blank(value))
        {
            return DomainErrors.ValueRequired;
        }

        Value = value;
        ModifiedBy = modifiedBy;
        ModifiedAt = now;

        return Result.Success();
    }
}
