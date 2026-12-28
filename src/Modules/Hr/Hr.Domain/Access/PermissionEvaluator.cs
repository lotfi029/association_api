using BuildingBlocks.Access;
using SharedKernel;

namespace Hr.Domain.Access;

/// <summary>
/// Pure evaluation logic (ACCESS-MANAGEMENT §6). No <c>DbContext</c>, no clock, no I/O - the two
/// queries live in <c>Hr.Infrastructure</c>; this class only combines what they returned. Ported
/// unchanged from Association, including <see cref="ExpandDenials"/> - CLAUDE.md's own note: the
/// evaluator code is the spec, ACCESS-MANAGEMENT.md §6.3/T10 describe the pre-<c>ExpandDenials</c>
/// behaviour and are stale.
/// </summary>
internal static class PermissionEvaluator
{
    /// <summary>
    /// <c>effective = ( roleGrants ∪ live grants ) − live denies</c>, implications expanded, deny
    /// re-applied. <paramref name="liveOverrides"/> must already be filtered to "ExpiresAt is
    /// null or still in the future" by the caller - this method does not filter by time itself.
    /// </summary>
    public static Result<PermissionSet> Evaluate(
        Guid userId,
        IReadOnlyCollection<string> roleGrants,
        IReadOnlyCollection<(string Permission, bool IsGranted, DateTimeOffset? ExpiresAt)> liveOverrides,
        IPermissionRegistry registry,
        string stamp)
    {
        HashSet<string> granted = EffectiveOf(roleGrants, liveOverrides, registry);

        DateTimeOffset validUntil = liveOverrides
            .Where(o => o.ExpiresAt.HasValue)
            .Select(o => o.ExpiresAt!.Value)
            .DefaultIfEmpty(DateTimeOffset.MaxValue)
            .Min();

        return PermissionSet.Create(userId, granted, stamp, validUntil);
    }

    /// <summary>association_docs#179: what one role changes for one person - what giving it adds, which is also what removing
    /// it takes away: the permissions they can use with it and not without it. <paramref name="otherGrants"/> are those of
    /// their other roles; <paramref name="liveOverrides"/> as in <see cref="Evaluate"/>.</summary>
    public static IReadOnlySet<string> EffectOfRole(
        IReadOnlyCollection<string> otherGrants,
        IReadOnlyCollection<string> roleGrants,
        IReadOnlyCollection<(string Permission, bool IsGranted, DateTimeOffset? ExpiresAt)> liveOverrides,
        IPermissionRegistry registry)
    {
        HashSet<string> effect = EffectiveOf([.. otherGrants, .. roleGrants], liveOverrides, registry);
        effect.ExceptWith(EffectiveOf(otherGrants, liveOverrides, registry));
        return effect;
    }

    private static HashSet<string> EffectiveOf(
        IReadOnlyCollection<string> roleGrants,
        IReadOnlyCollection<(string Permission, bool IsGranted, DateTimeOffset? ExpiresAt)> liveOverrides,
        IPermissionRegistry registry)
    {
        var denied = new HashSet<string>(
            liveOverrides.Where(o => !o.IsGranted).Select(o => o.Permission), StringComparer.Ordinal);

        // A deny has to travel UP the implication chain, not just survive its expansion
        // downward. Denying HR.Employees.View while a role still grants HR.Employees.Update
        // (which ImpliedBy's View) would otherwise leave Update in the set - the user could not
        // open the employee list and could still save edits to it. Denying a permission
        // therefore denies everything that would grant it by implication.
        denied = ExpandDenials(denied, registry);

        var granted = new HashSet<string>(roleGrants, StringComparer.Ordinal);
        granted.UnionWith(liveOverrides.Where(o => o.IsGranted).Select(o => o.Permission));
        granted.ExceptWith(denied);

        granted = ExpandImplications(granted, registry);

        // Deny always wins, including against an implication just restored by ExpandImplications
        // (FR-ROL-006).
        granted.ExceptWith(denied);
        return granted;
    }

    /// <summary>RV1 (HR-M2): true when denying <paramref name="denies"/> removes <paramref
    /// name="permission"/> - directly, or through <see cref="ExpandDenials"/> (denying
    /// <c>Identity.Roles.View</c> also removes <c>Identity.Roles.AssignPermissions</c>, which implies
    /// it). G1 must run on this, never on an exact string match.</summary>
    public static bool DenialRemoves(IEnumerable<string> denies, string permission, IPermissionRegistry registry) =>
        ExpandDenials(new HashSet<string>(denies, StringComparer.Ordinal), registry).Contains(permission);

    /// <summary>RV1 (HR-M2): every permission whose live deny removes <paramref name="permission"/> -
    /// the permission itself plus the chain it implies (fixed point), the inverse view of
    /// <see cref="ExpandDenials"/>.</summary>
    public static IReadOnlyList<string> DenialsThatRemove(string permission, IPermissionRegistry registry)
    {
        var chain = new List<string> { permission };
        for (int i = 0; i < chain.Count; i++)
        {
            foreach (string implied in registry.ImplicationsOf(chain[i]))
            {
                if (!chain.Contains(implied, StringComparer.Ordinal))
                {
                    chain.Add(implied);
                }
            }
        }

        return chain;
    }

    /// <summary>Every permission whose own implication chain reaches a denied one, plus the
    /// denials themselves. Transitive: if C implies B and B implies A, denying A denies B and C.</summary>
    /// <summary>Everything a denial of <paramref name="permission"/> takes away: itself, and whatever
    /// needs it by implication. Lifting the denial may hand all of it back.</summary>
    public static IReadOnlySet<string> RemovedByDenialOf(string permission, IPermissionRegistry registry) =>
        ExpandDenials(new HashSet<string>([permission], StringComparer.Ordinal), registry);

    private static HashSet<string> ExpandDenials(HashSet<string> denied, IPermissionRegistry registry)
    {
        if (denied.Count == 0)
        {
            return denied;
        }

        var expanded = new HashSet<string>(denied, StringComparer.Ordinal);

        // Fixed point rather than one pass: adding C above can make D (which implies C) deniable
        // too, and the registry does not guarantee any ordering that would make one pass enough.
        bool addedAny;
        do
        {
            addedAny = false;
            foreach (PermissionDefinition definition in registry.All)
            {
                if (expanded.Contains(definition.Permission))
                {
                    continue;
                }

                if (registry.ImplicationsOf(definition.Permission).Any(expanded.Contains))
                {
                    expanded.Add(definition.Permission);
                    addedAny = true;
                }
            }
        }
        while (addedAny);

        return expanded;
    }

    /// <summary>Adds every granted permission's full <c>ImpliedBy</c> chain, at evaluation time
    /// only - stored claims are never rewritten.
    /// <para>
    /// <b>INV-FIX-1/C4 fix: fixed point, not one pass.</b> Every chain in this registry until
    /// N2/H2/D2 was exactly one level deep (an action ImpliedBy its own entity's View), so a
    /// single `foreach (permission in granted)` pass happened to reach the whole chain. D2's
    /// <c>Warehouses.OperateAll</c> - ImpliedBy <c>Stock.ViewAllWarehouses</c>, itself ImpliedBy
    /// <c>Stock.View</c> - is this registry's first two-level chain: a user granted only
    /// <c>OperateAll</c> would gain <c>ViewAllWarehouses</c> on the first pass but never
    /// <c>Stock.View</c>, since the original loop iterated the un-expanded <paramref
    /// name="granted"/> set rather than the growing result. Matches <see cref="ExpandDenials"/>'s
    /// own already-correct fixed-point shape, ported to this direction instead of relying on
    /// every future chain staying one level deep.
    /// </para>
    /// </summary>
    public static HashSet<string> ExpandImplications(IEnumerable<string> granted, IPermissionRegistry registry)
    {
        var expanded = new HashSet<string>(granted, StringComparer.Ordinal);

        bool addedAny;
        do
        {
            addedAny = false;
            foreach (string permission in expanded.ToArray())
            {
                foreach (string implied in registry.ImplicationsOf(permission))
                {
                    if (expanded.Add(implied))
                    {
                        addedAny = true;
                    }
                }
            }
        }
        while (addedAny);

        return expanded;
    }

    /// <summary>
    /// permission -&gt; the distinct role names that grant it, whether by a direct claim or by
    /// implication from one - what H8's <c>IsScopeLimitedFor</c> and a future provenance query
    /// both need: a role granting only <c>.Update</c> (which implies <c>.View</c>) is a granting
    /// role for <c>.View</c> too, even though no claim names <c>.View</c> directly.
    /// </summary>
    public static Dictionary<string, HashSet<string>> BuildGrantingRolesMap(
        IReadOnlyCollection<(string RoleName, string Permission)> roleClaims, IPermissionRegistry registry)
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach ((string? roleName, string? permission) in roleClaims)
        {
            AddGrantingRole(map, permission, roleName);
            foreach (string implied in registry.ImplicationsOf(permission))
            {
                AddGrantingRole(map, implied, roleName);
            }
        }

        return map;
    }

    private static void AddGrantingRole(Dictionary<string, HashSet<string>> map, string permission, string roleName)
    {
        if (!map.TryGetValue(permission, out HashSet<string>? roleNames))
        {
            roleNames = new HashSet<string>(StringComparer.Ordinal);
            map[permission] = roleNames;
        }

        roleNames.Add(roleName);
    }
}
