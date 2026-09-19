namespace Hr.Contracts;

/// <summary>
/// Declared by <c>Hr.Contracts</c> on loan (H1's resolution of the FR §4.1 gap): Association's
/// <c>JobTitleCommands.cs</c>/<c>ContractTypeCommands.cs</c> gate admin CRUD on these two bare
/// strings rather than a lookup-specific permission - "gate under Settings.View/Settings.Update
/// rather than invent a permission string mid-phase" (PHASE-2-PLAN.md §2.1's ruling, carried
/// forward here rather than reinvented). They belong to Notification/Settings in the source,
/// which is out of scope here; when a Settings module is eventually built, the permission
/// catalog de-duplicates by string rather than HR losing these constants outright (CLAUDE.md's
/// answered-questions table).
/// </summary>
public static class SettingsPermissions
{
    public const string View = "Settings.View";
    public const string Update = "Settings.Update";
}
