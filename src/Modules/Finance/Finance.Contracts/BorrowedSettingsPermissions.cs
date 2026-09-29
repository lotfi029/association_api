namespace Finance.Contracts;

/// <summary>O9: <c>fin.Settings</c> is edited through the borrowed <c>Settings.View</c>/<c>Settings.Update</c> (Admin), the
/// same strings <c>Hr.Contracts.SettingsPermissions</c> declares - a local copy, like
/// <c>Inventory.Contracts.BorrowedSettingsPermissions</c>, because no module references another module's Contracts for a
/// constant. Finance's permission source does not declare them (Hr does), so the catalog stays at 184.</summary>
public static class BorrowedSettingsPermissions
{
    public const string View = "Settings.View";
    public const string Update = "Settings.Update";
}
