namespace Hr.Domain.Access;

/// <summary>The single place that knows every permission this module declares. Code is
/// authoritative - there is no synced database catalog (H1's decision to drop
/// <c>PermissionCatalogEntry</c> - nothing in scope reads it).</summary>
internal interface IPermissionRegistry
{
    IReadOnlyList<PermissionDefinition> All { get; }

    bool Exists(string permission);

    /// <summary>The prerequisite chain for a permission, following <c>ImpliedBy</c>. Used by
    /// <see cref="PermissionEvaluator"/> to expand an effective set.</summary>
    IReadOnlyList<string> ImplicationsOf(string permission);
}
