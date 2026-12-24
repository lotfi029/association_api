using Hr.Contracts.Preferences;
using Hr.Domain.Preferences;

namespace Hr.Application.Features.Preferences;

/// <summary>OP-71: the row as the contract both the read and the save answer.</summary>
internal static class EmployeePreferencesMapping
{
    public static MyPreferences ToContract(this EmployeePreferences p) => new(p.MenuPins, p.CreatePins, p.ReportPins);
}
