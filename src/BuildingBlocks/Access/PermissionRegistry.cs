namespace BuildingBlocks.Access;

/// <summary>
/// The concrete <see cref="IPermissionRegistry"/>, aggregating every DI-registered
/// <see cref="IPermissionSource"/> (N0.1 - promoted from Hr.Infrastructure, where it held Hr's 38
/// definitions as a hardcoded literal list). Built once and held as a singleton, registered in
/// <c>Api.DI.AddApi</c> - the composition root, since it must see every module's own source
/// registration regardless of module load order.
/// </summary>
public sealed class PermissionRegistry : IPermissionRegistry
{
    private readonly List<PermissionDefinition> _all;
    private readonly Dictionary<string, string> _impliedByOf;

    public PermissionRegistry(IEnumerable<IPermissionSource> sources)
    {
        _all = [];

        foreach (IPermissionSource source in sources)
        {
            IReadOnlyList<PermissionDefinition> declared = source.Declare();
            if (declared.Count != source.ExpectedCount)
            {
                throw new InvalidOperationException(
                    $"{source.GetType().Name} declared {declared.Count} permissions; expected "
                    + $"{source.ExpectedCount}. Fix the mismatch before this ships - a wrong count "
                    + "here means either a missing constant or a duplicate.");
            }

            foreach (PermissionDefinition definition in declared)
            {
                if (_all.Any(d => d.Permission == definition.Permission))
                {
                    throw new InvalidOperationException(
                        $"Duplicate permission string '{definition.Permission}' declared by more "
                        + "than one IPermissionSource.");
                }

                _all.Add(definition);
            }
        }

        // permission -> what IT implies (its own ImpliedBy target), e.g. "Update" -> "View".
        // Not a reverse/grouped map - PermissionEvaluator.ExpandImplications reads
        // ImplicationsOf(permission) as "what permission itself implies", singular per
        // permission, since ImpliedBy is a single prerequisite, not a set.
        _impliedByOf = _all
            .Where(d => d.ImpliedBy is not null)
            .ToDictionary(d => d.Permission, d => d.ImpliedBy!);
    }

    public IReadOnlyList<PermissionDefinition> All => _all;

    public bool Exists(string permission) => _all.Any(d => d.Permission == permission);

    public IReadOnlyList<string> ImplicationsOf(string permission) =>
        _impliedByOf.TryGetValue(permission, out string? implied) ? [implied] : [];
}
