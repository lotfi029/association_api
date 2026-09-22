namespace BuildingBlocks.Access;

/// <summary>
/// One module's contribution to the aggregated <see cref="IPermissionRegistry"/>. Registered as
/// <c>IPermissionSource</c> in DI by each module's own <c>Register(...)</c> - the aggregating
/// <see cref="PermissionRegistry"/> collects every registered source at construction.
/// <para>
/// Pull-based deliberately: WBF's own <c>IPermissionSource.Declare(IPermissionRegistry registry)</c>
/// (push-based, calling <c>registry.Register(new(...))</c>) belongs to its reflection-based
/// <c>AssemblyScanner.FindImplementations&lt;IPermissionSource&gt;()</c> discovery model, which
/// this repo does not use. Here, DI already knows every registered source by the time
/// <see cref="PermissionRegistry"/> is constructed, so there is nothing for a mutator to add that
/// a plain return value doesn't already give it.
/// </para>
/// </summary>
public interface IPermissionSource
{
    /// <summary>How many <see cref="PermissionDefinition"/>s <see cref="Declare"/> must return.
    /// Checked by <see cref="PermissionRegistry"/> at startup - a mismatch means a missing
    /// constant or a duplicate in this source specifically, not in the aggregate.</summary>
    int ExpectedCount { get; }

    IReadOnlyList<PermissionDefinition> Declare();
}
