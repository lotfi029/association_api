namespace Beneficiaries.Contracts;

/// <summary>
/// split-sup-ben Phase 4 (scaffolded here in Phase 2 alongside the rest of this module's
/// permission surface): <c>SocialStatus</c>/<c>CaseType</c> (moving here in Phase 4) are gated on
/// the same <c>Settings.View</c>/<c>Settings.Update</c> permission strings Hr's own small lookups
/// use - matching Inventory's OWN identical <c>BorrowedSettingsPermissions</c> (N3), which this is
/// a direct copy of, not a reference to it (CLAUDE.md's own rule: "no module references another
/// module at any layer" - the two modules share the permission STRING, already seeded and granted
/// via Hr's own registry, never the C# symbol that declares it).
/// </summary>
public static class BorrowedSettingsPermissions
{
    public const string View = "Settings.View";
    public const string Update = "Settings.Update";
}
