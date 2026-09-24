namespace Inventory.Contracts;

/// <summary>
/// Plan §2.6/N3: <c>ContributionKind</c> (and any future small Inventory lookup with no dedicated
/// permission group) is gated on the same <c>Settings.View</c>/<c>Settings.Update</c> permission
/// strings Hr's own small lookups (JobTitle/ContractType, H9) use - matching the source's own
/// precedent that these constants are "on loan" to whichever module needs a settings-style gate
/// before a real Settings module exists (CLAUDE.md's "Follow-on: Settings.* ownership" answered
/// question).
/// <para>
/// <b>A local copy of the string values, not a reference to <c>Hr.Contracts.SettingsPermissions</c></b> -
/// CLAUDE.md's own rule: "no module references another module at any layer." The two modules
/// share the permission STRING (already seeded and granted via Hr's `PermissionRegistry`/
/// `RoleClaimSeeder`), not the C# symbol that declares it. Referenced by symbol here, never as a
/// bare string, satisfying the "never a bare string" convention on Inventory's own side of the
/// boundary.
/// </para>
/// </summary>
public static class BorrowedSettingsPermissions
{
    public const string View = "Settings.View";
    public const string Update = "Settings.Update";
}
