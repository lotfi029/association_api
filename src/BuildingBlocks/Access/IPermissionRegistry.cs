namespace BuildingBlocks.Access;

/// <summary>The single place that knows every permission every module declares. Code is
/// authoritative - there is no synced database catalog (H1's decision to drop
/// <c>PermissionCatalogEntry</c> - nothing in scope reads it). Aggregated at startup (N0.1) from
/// every DI-registered <see cref="IPermissionSource"/> - one per module.</summary>
public interface IPermissionRegistry
{
    IReadOnlyList<PermissionDefinition> All { get; }

    bool Exists(string permission);

    /// <summary>The prerequisite chain for a permission, following <c>ImpliedBy</c>. Used by
    /// Hr's <c>PermissionEvaluator</c> to expand an effective set.</summary>
    IReadOnlyList<string> ImplicationsOf(string permission);
}
