using Hr.Domain.Errors;
using SharedKernel;

namespace Hr.Domain.Preferences;

/// <summary>OP-71: what one employee pinned - menu pages, create buttons and reports - so the pins follow the person to any
/// device. One row per employee, created on the first save. An id is opaque here: the web drops one it does not know.
/// <para>Not <see cref="IAuditable"/> on purpose: a change-log row per pin is noise. No <c>Entity</c> base: the employee's id
/// is the key.</para></summary>
internal sealed class EmployeePreferences
{
    public const int MaxIds = 50;
    public const int MaxIdLength = 64;

    private EmployeePreferences()
    {
    }

    public Guid EmployeeId { get; private init; }
    public string[] MenuPins { get; private set; } = [];
    public string[] CreatePins { get; private set; } = [];
    public string[] ReportPins { get; private set; } = [];

    public static Result<EmployeePreferences> Create(Guid employeeId)
    {
        if (employeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new EmployeePreferences { EmployeeId = employeeId };
    }

    /// <summary>Replaces the one list <paramref name="key"/> names. The order is kept; a repeated id stays at its first place.
    /// <see cref="MaxIds"/> counts the ids as sent, before the repeats are dropped.</summary>
    public Result Replace(string? key, IReadOnlyList<string?>? ids)
    {
        // First, so an unknown key is refused as such whatever the list holds.
        Action<string[]> save;
        switch (key)
        {
            case PreferenceKeys.MenuPins:
                save = pins => MenuPins = pins;
                break;
            case PreferenceKeys.CreatePins:
                save = pins => CreatePins = pins;
                break;
            case PreferenceKeys.ReportPins:
                save = pins => ReportPins = pins;
                break;
            default:
                return PreferenceErrors.UnknownKey;
        }

        if (ids is null)
        {
            return DomainErrors.ValueRequired;
        }

        if (ids.Count > MaxIds)
        {
            return PreferenceErrors.TooManyIds;
        }

        List<string> kept = [];
        foreach (string? id in ids)
        {
            // A control character is refused too: Postgres text can't hold U+0000.
            if (string.IsNullOrWhiteSpace(id) || id.Length > MaxIdLength || id.Any(char.IsControl))
            {
                return PreferenceErrors.InvalidId;
            }

            if (!kept.Contains(id))
            {
                kept.Add(id);
            }
        }

        save([.. kept]);
        return Result.Success();
    }
}

/// <summary>The three keys of <c>PUT /api/employees/me/preferences/{key}</c>, matched exactly.</summary>
internal static class PreferenceKeys
{
    public const string MenuPins = "menuPins";
    public const string CreatePins = "createPins";
    public const string ReportPins = "reportPins";
}
